<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Plan;

use App\Doctrine\ReloadableEntityManagerInterface;
use App\Entity\Station;
use App\Entity\StationMedia;
use App\Entity\StationQueue;
use App\Event\Radio\AnnotateNextSong;
use App\Event\Radio\BuildQueue;
use DateTimeImmutable;
use DateTimeZone;
use Psr\Log\LoggerInterface;
use Throwable;

/**
 * Insertion souple dans la file de l'AutoDJ. L'antenne d'abord : toute exception est journalisée et
 * AzuraCast choisit alors son titre comme d'habitude.
 */
final class QueueListener
{
    public function __construct(
        private readonly ReloadableEntityManagerInterface $em,
        private readonly LoggerInterface $logger,
    ) {
    }

    public function onBuildQueue(BuildQueue $event): void
    {
        if ($event->isInterrupting()) {
            return; // Heure stricte : étape 03b.
        }

        try {
            $this->insertDue($event);
        } catch (Throwable $e) {
            $this->logger->error('Portail : insertion impossible, l\'AutoDJ continue seul.', ['exception' => $e]);
        }
    }

    /** Les sons du plan sont joués en entier, sans fondu : un spot n'est jamais rogné par le suivant. */
    public function onAnnotate(AnnotateNextSong $event): void
    {
        try {
            $queueId = $event->getQueue()?->id;
            $media = $event->getMedia();
            if ($queueId === null || $media === null || !(new PlanStore($this->em->getConnection()))->isLinked($queueId)) {
                return;
            }
            $event->addAnnotations([
                'azuracast_autocue' => true,
                'autocue_cue_in' => 0.0,
                'autocue_cue_out' => $media->length,
                'autocue_fade_in' => 0.0,
                'autocue_fade_out' => 0.0,
                'autocue_start_next' => $media->length,
            ]);
        } catch (Throwable $e) {
            $this->logger->error('Portail : annotation impossible, fondu par défaut.', ['exception' => $e]);
        }
    }

    private function insertDue(BuildQueue $event): void
    {
        $station = $event->getStation();
        $db = $this->em->getConnection();
        $store = new PlanStore($db);
        $at = DateTimeImmutable::createFromInterface($event->getExpectedPlayTime())
            ->setTimezone(new DateTimeZone('UTC'))
            ->format('Y-m-d H:i:s');

        $store->releaseLost($station->id);
        if ($store->due($station->id, $at) === []) {
            return;
        }

        $rows = [];
        $db->beginTransaction();
        try {
            $store->lock($station->id);
            // Relu sous verrou : un nouveau plan a pu arriver entre-temps.
            foreach ($store->due($station->id, $at) as $item) {
                $rows = $this->rows($station, $item);
                $first = reset($rows);
                if ($first !== false && $first->song_id !== $event->getLastPlayedSongId()) {
                    break;
                }
                // Aucun son restant, ou même titre que le précédent : AzuraCast n'en garderait aucune preuve.
                $this->logger->warning('Portail : élément non inséré à ce tour.', ['item' => $item->id]);
                $rows = [];
            }

            if ($rows !== []) {
                foreach ($rows as $row) {
                    $this->em->persist($row);
                }
                $this->em->flush();
                foreach ($rows as $position => $row) {
                    $store->link($row->id, $station->id, $item->id, $position);
                }
            }
            $db->commit();
        } catch (Throwable $e) {
            $db->rollBack();
            foreach ($rows as $row) {
                $this->em->detach($row);
            }
            throw $e;
        }

        if ($rows !== []) {
            $event->setNextSongs(array_values($rows));
            $this->logger->info('Portail : élément mis en file.', ['item' => $item->id, 'expected' => $at]);
        }
    }

    /** @return array<int, StationQueue> par position ; un son supprimé depuis l'envoi du plan est sauté */
    private function rows(Station $station, PlanItem $item): array
    {
        $rows = [];
        foreach ($item->media as $position => $uniqueId) {
            $media = $this->em->getRepository(StationMedia::class)->findOneBy([
                'unique_id' => $uniqueId,
                'storage_location' => $station->media_storage_location,
            ]);
            if ($media instanceof StationMedia) {
                $rows[$position] = StationQueue::fromMedia($station, $media);
            }
        }
        return $rows;
    }
}
