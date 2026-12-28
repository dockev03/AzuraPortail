<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Plan;

use App\Doctrine\ReloadableEntityManagerInterface;
use App\Entity\Station;
use App\Entity\StationMedia;
use App\Entity\StationQueue;
use Closure;
use Psr\Log\LoggerInterface;
use Throwable;

/** Transforme l'élément dû en lignes de file rattachées au plan, sous verrou et en une transaction. */
final class ItemQueuer
{
    public function __construct(
        private readonly ReloadableEntityManagerInterface $em,
        private readonly LoggerInterface $logger,
    ) {
    }

    /**
     * @param ?string $previousSongId titre qui précède ; le même titre deux fois de suite ne laisse aucune preuve
     * @param null|Closure(StationQueue, PlanItem): void $prepare appelé sur chaque ligne avant l'enregistrement
     * @return list<StationQueue> vide si rien n'est dû
     */
    public function insertDue(
        Station $station,
        string $at,
        string $mode,
        ?string $previousSongId,
        ?Closure $prepare = null,
        bool $voice = false
    ): array {
        $db = $this->em->getConnection();
        $store = new PlanStore($db);

        $store->releaseLost($station->id);
        if ($store->due($station->id, $at, $mode, $voice) === []) {
            return [];
        }

        $rows = [];
        $db->beginTransaction();
        try {
            $store->lock($station->id);
            // Relu sous verrou : un nouveau plan a pu arriver entre-temps.
            foreach ($store->due($station->id, $at, $mode, $voice) as $item) {
                $rows = $this->rows($station, $item);
                $first = reset($rows);
                if ($first !== false && $first->song_id !== $previousSongId) {
                    break;
                }
                // Son manquant, ou même titre que le précédent : AzuraCast n'en garderait aucune preuve.
                $this->logger->warning('Portail : élément non inséré à ce tour.', ['item' => $item->id]);
                $rows = [];
            }

            if ($rows !== []) {
                foreach ($rows as $row) {
                    if ($prepare !== null) {
                        $prepare($row, $item);
                    }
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
            // Après un échec d'écriture, Doctrine ferme le gestionnaire. Celui d'AzuraCast sait se rouvrir.
            if (!$this->em->isOpen() && method_exists($this->em, 'open')) {
                $this->em->open();
            }
            throw $e;
        }

        if ($rows !== []) {
            $this->logger->info('Portail : élément mis en file.', ['item' => $item->id, 'mode' => $mode, 'expected' => $at]);
        }
        return array_values($rows);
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
        return $item->canPlayWith(count($rows)) ? $rows : [];
    }
}
