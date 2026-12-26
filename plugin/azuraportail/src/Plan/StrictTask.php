<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Plan;

use App\Entity\Station;
use App\Entity\StationQueue;
use App\Event\Radio\AnnotateNextSong;
use App\Radio\Adapters;
use App\Radio\Backend\Liquidsoap;
use App\Radio\Enums\LiquidsoapQueues;
use App\Sync\Task\AbstractTask;
use App\Utilities\Time;
use Psr\EventDispatcher\EventDispatcherInterface;
use Throwable;

/**
 * Heure stricte et urgences : chaque minute, envoie l'élément dû dans la file d'interruption de Liquidsoap.
 * Tâche propre au plugin, car celle d'AzuraCast exige une playlist d'interruption jouable (ADR-26).
 */
final class StrictTask extends AbstractTask
{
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
                $this->playDue($store, $stationId);
            } catch (Throwable $e) {
                $this->logger->error('Portail : heure stricte impossible, l\'antenne continue.', ['station' => $stationId, 'exception' => $e]);
            }
        }
    }

    private function playDue(PlanStore $store, int $stationId): void
    {
        $at = gmdate('Y-m-d H:i:s');
        if ($store->due($stationId, $at, PlanItem::STRICT) === []) {
            return;
        }
        // Pendant un direct, Liquidsoap garderait le son pour l'après : l'élément attend, tant que sa fenêtre est ouverte.
        if ($store->isLive($stationId)) {
            $this->logger->info('Portail : heure stricte en attente, direct en cours.', ['station' => $stationId]);
            return;
        }

        $station = $this->em->find(Station::class, $stationId);
        if (!$station instanceof Station || !$station->supportsAutoDjQueue()) {
            return;
        }
        $backend = $this->adapters->getBackendAdapter($station);
        if (!$backend instanceof Liquidsoap) {
            return;
        }
        if (!$backend->isQueueEmpty($station, LiquidsoapQueues::Interrupting)) {
            $this->logger->info('Portail : heure stricte en attente, un autre élément strict passe.', ['station' => $stationId]);
            return;
        }

        // Avant de couper : la reprise du titre coupé réécrit l'heure qui sert au rattachement.
        $store->resolvePlays($stationId);

        $rows = (new ItemQueuer($this->em, $this->logger))->insertDue(
            $station,
            $at,
            PlanItem::STRICT,
            $store->currentSongId($stationId),
            static function (StationQueue $row, PlanItem $item): void {
                // Hors de la file normale. Pas d'heure de jeu estimée : elle ne vient que du passage réel.
                $row->is_played = true;
                $row->timestamp_played = null;
            }
        );
        $this->send($store, $backend, $station, $rows);
    }

    /** @param list<StationQueue> $rows */
    private function send(PlanStore $store, Liquidsoap $backend, Station $station, array $rows): void
    {
        $sent = 0;
        try {
            // Tout est annoté avant le premier envoi : un échec ici ne laisse rien à l'antenne.
            $tracks = [];
            foreach ($rows as $row) {
                $event = AnnotateNextSong::fromStationQueue($row, true);
                $this->dispatcher->dispatch($event);
                $tracks[] = $event->buildAnnotations();
                // Quand un son commence, AzuraCast marque « joués » tous ceux dont `timestamp_cued` est antérieur,
                // même jamais diffusés. Antidaté, le son strict ne fait rien perdre à la file normale.
                $row->timestamp_cued = Time::nowUtc()->subDay();
                $this->em->persist($row); // Suivi explicite chez AzuraCast : sans lui, rien n'est écrit.
            }
            $this->em->flush();

            foreach ($tracks as $track) {
                $backend->enqueue($station, LiquidsoapQueues::Interrupting, $track);
                $sent++;
            }
        } catch (Throwable $e) {
            // Rien n'est parti : l'élément redevient disponible à la minute suivante.
            $lost = array_slice($rows, $sent);
            $store->discard(array_map(static fn(StationQueue $row): int => $row->id, $lost));
            foreach ($lost as $row) {
                $this->em->detach($row);
            }
            throw $e;
        }
    }
}
