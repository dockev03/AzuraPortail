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

/** Arme une source réservée aux interventions, qui ne se retrouve jamais dans la file ordinaire. */
final class VoiceTrackTask extends AbstractTask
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
                $this->armDue($store, $stationId);
            } catch (Throwable) {
                $this->logger->warning('Portail : intervention H24 indisponible.', ['station' => $stationId]);
            }
        }
    }

    private function armDue(PlanStore $store, int $stationId): void
    {
        $at = gmdate('Y-m-d H:i:s');
        if ($store->isLive($stationId) || $store->due($stationId, $at, PlanItem::SOFT, PlanStore::LANE_VOICE) === []) {
            return;
        }
        if ($store->isHeldByShow($stationId, $at, $at)) {
            return; // Une émission préparée a ses propres voix.
        }

        $station = $this->em->find(Station::class, $stationId);
        if (!$station instanceof Station || !$station->supportsAutoDjQueue()) {
            return;
        }
        $backend = $this->adapters->getBackendAdapter($station);
        if (!$backend instanceof Liquidsoap) {
            return;
        }

        $item = null;
        $rows = (new ItemQueuer($this->em, $this->logger))->insertDue(
            $station,
            $at,
            PlanItem::SOFT,
            $store->currentSongId($stationId),
            static function (StationQueue $row, PlanItem $selected) use (&$item): void {
                $item = $selected;
                $row->is_played = true;
                $row->timestamp_played = null;
            },
            lane: PlanStore::LANE_VOICE
        );
        if ($rows === [] || !$item instanceof PlanItem) {
            return;
        }

        $length = 0.0;
        $uris = [];
        foreach ($rows as $row) {
            $event = AnnotateNextSong::fromStationQueue($row, true);
            $this->dispatcher->dispatch($event);
            // Le passage ne doit pas faire marquer « joués » les titres ordinaires en attente.
            $row->timestamp_cued = Time::nowUtc()->subDay();
            $this->em->persist($row);
            $length += $row->media?->length ?? $row->duration ?? 0;
            $uris[] = $event->buildAnnotations();
        }
        $this->em->flush();
        $command = VoiceTrackCommand::build($item, $length, $uris);
        $response = $backend->command($station, $command)[0] ?? '';
        if (VoiceTrackCommand::refusesMix($command, $response)) {
            $this->logger->warning('Portail : station à redémarrer, les trois sons passent à la suite.', ['item' => $item->id]);
            $chain = new PlanItem($item->id, $item->kind, $item->dueAt, $item->windowEnd, $item->mode, $item->priority, $item->media);
            $response = $backend->command($station, VoiceTrackCommand::build($chain, $length, $uris))[0] ?? '';
        }
        if ($response === 'busy' || $response === 'unavailable') {
            $store->discard(array_map(static fn(StationQueue $row): int => $row->id, $rows));
        } elseif ($response !== 'accepted' && $response !== 'expired_or_live') {
            $this->logger->warning('Portail : réponse Liquidsoap inattendue pour une intervention.', ['item' => $item->id]);
        }
        // Un refus lié au direct et une réponse perdue consomment l'occurrence, pour éviter tout rattrapage.
    }
}
