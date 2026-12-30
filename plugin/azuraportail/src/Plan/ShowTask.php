<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Plan;

use App\Entity\Station;
use App\Entity\StationQueue;
use App\Event\Radio\AnnotateNextSong;
use App\Radio\Adapters;
use App\Radio\Backend\Liquidsoap;
use App\Sync\Task\AbstractTask;
use App\Utilities\Time;
use Psr\EventDispatcher\EventDispatcherInterface;
use Throwable;

/**
 * Émission voice-trackée (VT-08) : chaque minute, garde quelques minutes de sons d'avance dans la source dédiée.
 * Les écrans et chroniques souples dus sont glissés entre deux sons et restent des éléments à part entière.
 * Émission enregistrée (PAD-04) : ses parties passent en entier, les écrans seulement aux coupures choisies.
 * Si cette tâche s'arrête, la réserve se vide et l'AutoDJ reprend.
 */
final class ShowTask extends AbstractTask
{
    /** Réserve visée, en secondes : plusieurs passages manqués de la tâche ne s'entendent pas. */
    private const AHEAD = 300;
    /** Groupes de sons envoyés au plus par passage. */
    private const MAX_GROUPS = 40;

    public function __construct(
        private readonly Adapters $adapters,
        private readonly EventDispatcherInterface $dispatcher,
    ) {
    }

    public static function getSchedulePattern(): string
    {
        return self::SCHEDULE_EVERY_MINUTE;
    }

    public function run(bool $force = false): void
    {
        $store = new PlanStore($this->em->getConnection());
        foreach ($store->stations() as $stationId) {
            try {
                foreach ($store->currentShows($stationId, gmdate('Y-m-d H:i:s')) as $item) {
                    if (!$this->follow($store, $stationId, $item)) {
                        break; // La suivante attend que celle-ci rende la source.
                    }
                }
            } catch (Throwable $e) {
                $this->logger->error('Portail : émission préparée en difficulté, l\'AutoDJ prend le relais.', ['station' => $stationId, 'exception' => $e]);
            }
        }
    }

    /** @return bool la source est libre pour l'émission suivante */
    private function follow(PlanStore $store, int $stationId, PlanItem $item): bool
    {
        $station = $this->em->find(Station::class, $stationId);
        $backend = $station instanceof Station && $station->supportsAutoDjQueue()
            ? $this->adapters->getBackendAdapter($station) : null;
        if (!$backend instanceof Liquidsoap) {
            $store->setShowState($stationId, $item->id, ShowState::UNAVAILABLE);
            return false;
        }

        $now = time();
        $dueAt = (int)strtotime($item->dueAt . ' UTC');
        $windowEnd = (int)strtotime($item->windowEnd . ' UTC');
        try {
            $status = ShowCommand::status($backend->command($station, 'portail_show.status')[0] ?? '');
        } catch (Throwable $e) {
            $store->setShowState($stationId, $item->id, ShowState::UNAVAILABLE);
            throw $e;
        }
        if ($status === null) {
            $this->logger->warning('Portail : station à redémarrer, l\'émission préparée ne peut pas passer.', ['item' => $item->id]);
            $store->setShowState($stationId, $item->id, ShowState::UNAVAILABLE);
            return false;
        }

        // Un direct fini avant l'heure de l'émission ne compte pas : la source est rouverte.
        $isOurs = $status['id'] === $item->id && ($status['state'] === 'open' || $now >= $dueAt);
        if (($isOurs && $status['state'] === 'live') || $store->crossedLive($stationId, $item, gmdate('Y-m-d H:i:s', $now))) {
            // Un direct arrête l'émission pour de bon. Les écrans en réserve repassent par l'AutoDJ.
            $backend->command($station, "portail_show.close {$item->id}");
            $this->finish($store, $stationId, ShowState::LIVE, $item);
            return true;
        }

        $list = $store->showList($stationId, $item);
        if ($isOurs) {
            $from = $store->nextShowPosition($stationId, $item->id, false);
        } else {
            if ($now >= $windowEnd) {
                $this->finish($store, $stationId, ShowState::ENDED, $item);
                return true;
            }
            // Station redémarrée en route : ce qui n'a pas commencé est oublié, puis renvoyé.
            $store->resolvePlays($stationId);
            $store->discardUnplayed($stationId);
            $from = $store->nextShowPosition($stationId, $item->id, true);
            $answer = trim($backend->command($station, ShowCommand::open($item))[0] ?? '');
            if ($answer !== 'accepted') {
                return false; // Direct en cours : jugé à l'heure de l'émission.
            }
            $status = ['id' => $item->id, 'state' => 'open', 'position' => -1, 'count' => 0, 'reserve' => 0];
        }

        $reserve = $status['reserve'];
        $follows = $status['position'] === $from - 1 && $status['count'] > 0;
        for ($i = 0; $i < self::MAX_GROUPS && $reserve < self::AHEAD; $i++) {
            $positions = $list->next($from, $follows);
            $expected = max($now, $dueAt) + (int)$reserve;
            if ($expected >= $windowEnd) {
                break;
            }
            if ($item->isRecorded()) {
                $length = $this->sendBreak($store, $backend, $station, $item, $from, $positions[0] ?? count($item->media), $status['position'], $expected);
                if ($length === null) {
                    break;
                }
                if ($length > 0) {
                    $reserve += $length;
                    $status['count']++;
                    continue;
                }
            }
            if ($positions === []) {
                break;
            }

            [$answer, $length, $last] = $this->send($store, $backend, $station, $item, $list, $positions, $status['position'], $expected);
            if ($answer === 'closed') {
                break;
            }
            if ($answer === 'late') {
                $follows = false; // L'AutoDJ a pris la main entre-temps : la voix n'a plus son titre.
                continue;
            }
            if ($last !== null) {
                $from = $last + 1;
                $follows = $answer === 'accepted';
                $status['position'] = $follows ? $last : $status['position'];
            }
            if ($answer === 'accepted') {
                $reserve += $length;
                $status['count']++;
            } else {
                $this->logger->warning('Portail : son illisible, sauté.', ['item' => $item->id, 'positions' => $positions]);
            }
        }

        // À la fin du créneau, le dernier son finit seul : la source peut déjà recevoir l'émission suivante.
        $isOver = $now >= $windowEnd
            ? $status['count'] <= 1
            : $status['count'] === 0 && $list->next($from, $follows) === [];
        if ($isOver) {
            $this->finish($store, $stationId, ShowState::ENDED, $item);
        } else {
            $store->setShowState($stationId, $item->id, ShowState::OPEN);
        }
        return $isOver;
    }

    /**
     * Envoie un écran dû, ou le groupe suivant, ou les deux.
     *
     * @param non-empty-list<int> $positions
     * @return array{string, float, ?int} réponse, secondes ajoutées, dernière position de l'émission envoyée
     */
    private function send(
        PlanStore $store, Liquidsoap $backend, Station $station, PlanItem $item, ShowList $list, array $positions,
        int $lastPosition, int $expected,
    ): array {
        $isVoiced = count($positions) > 1;
        $break = $item->isRecorded() ? [] : $this->takeBreak($store, $station, $list, $positions[0], $isVoiced, $expected);
        if ($break !== [] && !$isVoiced) {
            $positions = [];
        }

        $queuer = new ItemQueuer($this->em, $this->logger);
        $rows = $queuer->insertPositions($station, $item, $positions, self::prepare(...));
        $sounds = [];
        $length = 0.0;
        foreach ($rows as $position => $row) {
            $isVoice = $list->isVoice($position);
            $sounds[] = [$isVoice ? ShowCommand::VOICE : ($item->isRecorded() ? ShowCommand::SOUND : ShowCommand::SONG), $this->annotate($row)];
            $length += $row->media?->length ?? 0;
            if ($isVoice) {
                foreach ($break as $sound) {
                    $sounds[] = [ShowCommand::SOUND, $this->annotate($sound)];
                }
            }
        }
        if ($positions === []) {
            $sounds = array_map(fn(StationQueue $row): array => [ShowCommand::SOUND, $this->annotate($row)], $break);
        }
        foreach ($break as $row) {
            $length += $row->media?->length ?? 0;
        }
        $this->em->flush();

        $last = $positions === [] ? null : $positions[count($positions) - 1];
        if ($sounds === [] || ($positions !== [] && count($rows) !== count($positions))) {
            // Un son vient de disparaître d'AzuraCast.
            $store->discard(self::ids($break));
            return ['unavailable', 0.0, $last];
        }

        $mix = $isVoiced && $positions !== [] ? $item->voices[$positions[0]] ?? null : null;
        $answer = trim($backend->command($station, ShowCommand::push($item->id, $last ?? $lastPosition, $mix, $sounds))[0] ?? '');
        if ($answer === 'closed' || $answer === 'late') {
            $store->discard(self::ids([...$rows, ...$break]));
        } elseif ($answer !== 'accepted' && $positions !== []) {
            // Le groupe est sauté, l'écran attendra la jonction suivante.
            $store->discard(self::ids($break));
        }
        return [$answer, $length, $last];
    }

    /**
     * Prochain écran prévu à cette coupure d'une émission enregistrée. Illisible, il est sauté : l'émission continue.
     *
     * @return ?float secondes ajoutées, 0 si rien n'est à passer ici ; nul si la source est fermée
     */
    private function sendBreak(
        PlanStore $store, Liquidsoap $backend, Station $station, PlanItem $item, int $from, int $to, int $lastPosition,
        int $expected,
    ): ?float {
        $at = gmdate('Y-m-d H:i:s', $expected);
        foreach (ShowList::breaksBefore($item->breaks ?? [], $from, $to, $at) as $id) {
            $rows = (new ItemQueuer($this->em, $this->logger))->insertDue(
                $station, $at, PlanItem::SOFT, null, self::prepare(...), PlanStore::LANE_SHOW, [$id]
            );
            if ($rows === []) {
                continue;
            }
            $sounds = array_map(fn(StationQueue $row): array => [ShowCommand::SOUND, $this->annotate($row)], $rows);
            $this->em->flush();
            $answer = trim($backend->command($station, ShowCommand::push($item->id, $lastPosition, null, $sounds))[0] ?? '');
            if ($answer === 'accepted') {
                return array_sum(array_map(static fn(StationQueue $row): float => (float)($row->media?->length ?? 0), $rows));
            }
            $store->discard(self::ids($rows));
            if ($answer === 'closed') {
                return null;
            }
            $this->logger->warning('Portail : écran illisible, sauté.', ['item' => $id]);
        }
        return 0.0;
    }

    /**
     * Écran ou chronique souple dû à cette jonction. Entre un titre et sa voix, il attend une jonction sans voix,
     * sauf si sa fenêtre se ferme avant : il passe alors juste après la voix.
     *
     * @return list<StationQueue>
     */
    private function takeBreak(
        PlanStore $store, Station $station, ShowList $list, int $from, bool $isVoiced, int $expected,
    ): array {
        $at = gmdate('Y-m-d H:i:s', $expected);
        $due = $store->due($station->id, $at, PlanItem::SOFT, PlanStore::LANE_SHOW);
        if ($due === []) {
            return [];
        }
        if ($isVoiced) {
            $wait = $list->secondsToFreeJoint($from);
            if ($wait !== null && gmdate('Y-m-d H:i:s', $expected + (int)$wait) <= $due[0]->windowEnd) {
                return [];
            }
        }
        return (new ItemQueuer($this->em, $this->logger))->insertDue(
            $station, $at, PlanItem::SOFT, null, self::prepare(...), PlanStore::LANE_SHOW
        );
    }

    /** Hors de la file normale : l'AutoDJ ne doit pas prendre ces sons, ni leur supposer une heure de passage. */
    private static function prepare(StationQueue $row): void
    {
        $row->is_played = true;
        $row->timestamp_played = null;
    }

    private function annotate(StationQueue $row): string
    {
        $event = AnnotateNextSong::fromStationQueue($row, true);
        $this->dispatcher->dispatch($event);
        // Le passage ne doit pas faire marquer « joués » les titres ordinaires en attente.
        $row->timestamp_cued = Time::nowUtc()->subDay();
        $this->em->persist($row);
        return $event->buildAnnotations();
    }

    private function finish(PlanStore $store, int $stationId, string $state, PlanItem $item): void
    {
        $store->resolvePlays($stationId);
        $store->discardUnplayed($stationId);
        $store->setShowState($stationId, $item->id, $state);
        $this->logger->info('Portail : émission préparée terminée.', ['item' => $item->id, 'state' => $state]);
    }

    /**
     * @param array<int, StationQueue> $rows
     * @return list<int>
     */
    private static function ids(array $rows): array
    {
        return array_map(static fn(StationQueue $row): int => $row->id, array_values($rows));
    }
}
