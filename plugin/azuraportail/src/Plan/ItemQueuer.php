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
     * @param null|list<string> $only éléments prévus à cette coupure, dans l'ordre, même en avance sur leur heure
     * @return list<StationQueue> vide si rien n'est dû
     */
    public function insertDue(
        Station $station,
        string $at,
        string $mode,
        ?string $previousSongId,
        ?Closure $prepare = null,
        string $lane = PlanStore::LANE_QUEUE,
        ?array $only = null
    ): array {
        $db = $this->em->getConnection();
        $store = new PlanStore($db);

        $due = static fn(): array => $only === null
            ? $store->due($station->id, $at, $mode, $lane)
            : $store->planned($station->id, $at, $only);

        $store->releaseLost($station->id);
        if ($due() === []) {
            return [];
        }

        $rows = [];
        $db->beginTransaction();
        try {
            $store->lock($station->id);
            // Relu sous verrou : un nouveau plan a pu arriver entre-temps.
            foreach ($due() as $item) {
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
            $this->recover($rows);
            throw $e;
        }

        if ($rows !== []) {
            $this->logger->info('Portail : élément mis en file.', ['item' => $item->id, 'mode' => $mode, 'expected' => $at]);
        }
        return array_values($rows);
    }

    /**
     * Sons d'une émission préparée, hors de la file de l'AutoDJ.
     *
     * @param list<int> $positions
     * @param Closure(StationQueue): void $prepare
     * @return array<int, StationQueue> par position ; un son absent d'AzuraCast manque
     */
    public function insertPositions(Station $station, PlanItem $item, array $positions, Closure $prepare): array
    {
        if ($positions === []) {
            return [];
        }
        $db = $this->em->getConnection();
        $store = new PlanStore($db);
        $rows = [];
        $db->beginTransaction();
        try {
            $store->lock($station->id);
            // L'émission a pu être retirée du plan entre-temps.
            if ($store->hasItem($station->id, $item)) {
                foreach ($positions as $position) {
                    $row = $this->row($station, $item->media[$position]);
                    if ($row !== null) {
                        $prepare($row);
                        $this->em->persist($row);
                        $rows[$position] = $row;
                    }
                }
                $this->em->flush();
                foreach ($rows as $position => $row) {
                    $store->link($row->id, $station->id, $item->id, $position);
                }
            }
            $db->commit();
        } catch (Throwable $e) {
            $this->recover($rows);
            throw $e;
        }
        return $rows;
    }

    /** @return array<int, StationQueue> par position ; un son supprimé depuis l'envoi du plan est sauté */
    private function rows(Station $station, PlanItem $item): array
    {
        $rows = [];
        foreach ($item->media as $position => $uniqueId) {
            $row = $this->row($station, $uniqueId);
            if ($row !== null) {
                $rows[$position] = $row;
            }
        }
        return $item->canPlayWith(count($rows)) ? $rows : [];
    }

    private function row(Station $station, string $uniqueId): ?StationQueue
    {
        $media = $this->em->getRepository(StationMedia::class)->findOneBy([
            'unique_id' => $uniqueId,
            'storage_location' => $station->media_storage_location,
        ]);
        return $media instanceof StationMedia ? StationQueue::fromMedia($station, $media) : null;
    }

    /** @param array<int, StationQueue> $rows */
    private function recover(array $rows): void
    {
        $this->em->getConnection()->rollBack();
        foreach ($rows as $row) {
            $this->em->detach($row);
        }
        // Après un échec d'écriture, Doctrine ferme le gestionnaire. Celui d'AzuraCast sait se rouvrir.
        if (!$this->em->isOpen() && method_exists($this->em, 'open')) {
            $this->em->open();
        }
    }
}
