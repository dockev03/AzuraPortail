<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Plan;

use Doctrine\DBAL\ArrayParameterType;
use Doctrine\DBAL\Connection;

/**
 * Plan en base. Un élément est « commencé » dès qu'un de ses sons est remis à Liquidsoap : il n'est plus
 * rattrapable. Le verrou sur la ligne d'état sépare `PUT /plan` et la construction de la file.
 */
final class PlanStore
{
    private const KEEP_DAYS = 90;

    /** Qui demande ce qui est dû : la file de l'AutoDJ, la source des interventions, ou celle des émissions. */
    public const LANE_QUEUE = 'queue';
    public const LANE_VOICE = 'voice';
    public const LANE_SHOW = 'show';

    /** Une émission est prise en charge ce nombre de secondes avant son heure. */
    private const SHOW_NOTICE = 180;
    /** Sans nouvelle de la tâche des émissions pendant ce temps, l'AutoDJ reprend les écrans. */
    private const SHOW_SILENCE = 300;

    /** Condition SQL : l'élément `i` a au moins un son remis à Liquidsoap ou joué. */
    private const STARTED = 'EXISTS (SELECT 1 FROM portail_plan_queue l
        LEFT JOIN station_queue q ON q.id = l.queue_id
        WHERE l.station_id = i.station_id AND l.item_id = i.id
        AND (l.history_id IS NOT NULL OR q.sent_to_autodj = 1 OR q.is_played = 1))';

    public function __construct(private readonly Connection $db)
    {
    }

    public function revision(int $stationId): int
    {
        return (int)$this->db->fetchOne(
            'SELECT value FROM portail_state WHERE name = ?',
            [self::revisionKey($stationId)]
        );
    }

    public function replace(int $stationId, PlanDocument $plan): void
    {
        $this->ensureState($stationId);
        $this->db->transactional(function () use ($stationId, $plan): void {
            $this->lock($stationId);
            $hash = (string)$this->db->fetchOne(
                'SELECT value FROM portail_state WHERE name = ?',
                [self::hashKey($stationId)]
            );
            $revision = $this->revision($stationId);
            if ($hash !== '' && $plan->revision <= $revision) {
                if ($plan->revision === $revision && $plan->hash() === $hash) {
                    return;
                }
                throw new PlanException(409, 'stale_revision', "Révision périmée, la révision active est $revision.");
            }

            // Tout est contrôlé avant la première modification.
            $this->ensureKnownMedia($stationId, $plan->mediaIds());
            $this->releaseLost($stationId);

            $existing = $this->db->fetchAllAssociative(
                'SELECT i.*, ' . self::STARTED . ' AS started FROM portail_plan_item i
                 WHERE i.station_id = :station
                 AND ((i.due_at >= :from AND i.due_at < :to) OR i.id IN (:ids))',
                [
                    'station' => $stationId,
                    'from' => $plan->from,
                    'to' => $plan->to,
                    'ids' => array_map('strval', array_keys($plan->items)) ?: [''],
                ],
                ['ids' => ArrayParameterType::STRING]
            );

            $insert = $plan->items;
            $remove = [];
            foreach ($existing as $row) {
                $current = PlanItem::fromRow($row);
                $wanted = $plan->items[$current->id] ?? null;
                if ($wanted?->toRow() === $current->toRow()) {
                    // Inchangé : il garde sa place dans la file.
                    unset($insert[$current->id]);
                } elseif (!$row['started']) {
                    $remove[] = $current->id;
                } elseif ($wanted !== null) {
                    throw new PlanException(409, 'item_started', "Élément {$current->id} déjà commencé.");
                }
            }

            $this->remove($stationId, $remove);
            foreach ($insert as $item) {
                $this->db->insert('portail_plan_item', ['station_id' => $stationId] + $item->toRow());
            }
            $this->db->update('portail_state', ['value' => (string)$plan->revision], ['name' => self::revisionKey($stationId)]);
            $this->db->update('portail_state', ['value' => $plan->hash()], ['name' => self::hashKey($stationId)]);
        });
    }

    /** Ajoute ou remplace un élément, sans changer la révision du plan. */
    public function putItem(int $stationId, PlanItem $item): void
    {
        $this->ensureState($stationId);
        $this->db->transactional(function () use ($stationId, $item): void {
            $this->lock($stationId);
            $this->ensureKnownMedia($stationId, $item->kind === PlanItem::SHOW ? [] : array_values(array_unique($item->media)));
            $this->releaseLost($stationId);
            $current = $this->find($stationId, $item->id);
            if ($current !== null) {
                if (PlanItem::fromRow($current)->toRow() === $item->toRow()) {
                    return;
                }
                self::ensureNotStarted($current);
                $this->remove($stationId, [$item->id]);
            }
            $this->db->insert('portail_plan_item', ['station_id' => $stationId] + $item->toRow());
        });
    }

    /** Annule un élément non commencé, sans changer la révision du plan. */
    public function deleteItem(int $stationId, string $id): void
    {
        $this->ensureState($stationId);
        $this->db->transactional(function () use ($stationId, $id): void {
            $this->lock($stationId);
            $this->releaseLost($stationId);
            $current = $this->find($stationId, $id)
                ?? throw new PlanException(404, 'not_found', "Élément $id inconnu.");
            self::ensureNotStarted($current);
            $this->remove($stationId, [$id]);
        });
    }

    /** L'élément est-il toujours dans le plan, à l'identique ? */
    public function hasItem(int $stationId, PlanItem $item): bool
    {
        $row = $this->find($stationId, $item->id);
        return $row !== null && PlanItem::fromRow($row)->toRow() === $item->toRow();
    }

    /** À appeler dans une transaction. */
    public function lock(int $stationId): void
    {
        $this->db->fetchOne('SELECT value FROM portail_state WHERE name = ? FOR UPDATE', [self::revisionKey($stationId)]);
    }

    /** @return list<PlanItem> éléments de ce mode dus à cette heure et jamais mis en file, le prioritaire d'abord */
    public function due(int $stationId, string $at, string $mode, string $lane = self::LANE_QUEUE): array
    {
        // Heures UTC des deux côtés : les directs d'AzuraCast sont des colonnes DATETIME, pas des secondes.
        $kind = match ($lane) {
            self::LANE_VOICE => "i.kind = 'voice_track'
             AND NOT EXISTS (SELECT 1 FROM station_streamer_broadcasts b
                 WHERE b.station_id = i.station_id AND b.timestamp_start <= :at
                 AND (b.timestamp_end IS NULL OR b.timestamp_end > i.due_at))",
            self::LANE_SHOW => "i.kind NOT IN ('voice_track', 'show', 'clock')",
            default => "i.kind NOT IN ('voice_track', 'show')",
        };

        return array_map(PlanItem::fromRow(...), $this->db->fetchAllAssociative(
            "SELECT i.* FROM portail_plan_item i
             WHERE i.station_id = :station AND i.mode = :mode AND i.due_at <= :at AND i.window_end >= :at
             AND $kind
             AND NOT EXISTS (SELECT 1 FROM portail_plan_queue l WHERE l.station_id = i.station_id AND l.item_id = i.id)
             ORDER BY i.priority DESC, i.due_at, i.id",
            ['station' => $stationId, 'at' => $at, 'mode' => $mode]
        ));
    }

    /**
     * Éléments souples prévus à une coupure d'une émission enregistrée, s'ils n'ont pas commencé et ne sont pas périmés.
     *
     * @param list<string> $ids
     * @return list<PlanItem> dans l'ordre demandé
     */
    public function planned(int $stationId, string $at, array $ids): array
    {
        if ($ids === []) {
            return [];
        }
        $items = array_map(PlanItem::fromRow(...), $this->db->fetchAllAssociative(
            "SELECT i.* FROM portail_plan_item i
             WHERE i.station_id = ? AND i.mode = 'soft' AND i.window_end >= ? AND i.id IN (?)
             AND i.kind NOT IN ('voice_track', 'show', 'clock')
             AND NOT EXISTS (SELECT 1 FROM portail_plan_queue l WHERE l.station_id = i.station_id AND l.item_id = i.id)",
            [$stationId, $at, $ids],
            [2 => ArrayParameterType::STRING]
        ));
        usort($items, static fn(PlanItem $a, PlanItem $b): int => array_search($a->id, $ids, true) <=> array_search($b->id, $ids, true));
        return $items;
    }

    public function isLive(int $stationId): bool
    {
        return (bool)$this->db->fetchOne(
            'SELECT is_streamer_live = 1 OR current_streamer_id IS NOT NULL FROM station WHERE id = ?',
            [$stationId]
        );
    }

    /** Titre à l'antenne d'après l'historique. */
    public function currentSongId(int $stationId): ?string
    {
        $id = $this->db->fetchOne(
            'SELECT h.song_id FROM station s JOIN song_history h ON h.id = s.current_song_id WHERE s.id = ?',
            [$stationId]
        );
        return $id === false ? null : (string)$id;
    }

    /**
     * Oublie des lignes strictes que Liquidsoap n'a pas reçues.
     *
     * @param list<int> $queueIds
     */
    public function discard(array $queueIds): void
    {
        if ($queueIds === []) {
            return;
        }
        $types = [ArrayParameterType::INTEGER];
        $this->db->executeStatement('DELETE FROM portail_plan_queue WHERE history_id IS NULL AND queue_id IN (?)', [$queueIds], $types);
        $this->db->executeStatement('DELETE FROM station_queue WHERE id IN (?)', [$queueIds], $types);
    }

    public function link(int $queueId, int $stationId, string $itemId, int $position): void
    {
        $this->db->insert('portail_plan_queue', [
            'queue_id' => $queueId,
            'station_id' => $stationId,
            'item_id' => $itemId,
            'position' => $position,
        ]);
    }

    /** Ce son est-il de la musique : titre d'horloge ou d'un enchaînement ? Nul : il ne vient pas du plan. */
    public function isMusic(int $queueId): ?bool
    {
        $row = $this->db->fetchAssociative(
            'SELECT i.*, l.position FROM portail_plan_queue l
             JOIN portail_plan_item i ON i.station_id = l.station_id AND i.id = l.item_id
             WHERE l.queue_id = ?',
            [$queueId]
        );
        if ($row === false) {
            return null;
        }
        $item = PlanItem::fromRow($row);
        return $item->kind === PlanItem::CLOCK || $item->isChosenSong((int)$row['position']);
    }

    /**
     * Lignes de file supprimées par AzuraCast sans avoir été jouées (redémarrage, file vidée) :
     * un élément dont rien n'a été joué redevient disponible.
     */
    public function releaseLost(int $stationId): void
    {
        $this->db->executeStatement(
            'DELETE l FROM portail_plan_queue l
             LEFT JOIN station_queue q ON q.id = l.queue_id
             WHERE l.station_id = ? AND l.history_id IS NULL AND q.id IS NULL',
            [$stationId]
        );
    }

    /**
     * Retire de la file nos lignes périmées, pas encore remises à Liquidsoap : élément non commencé, ou reste
     * d'un élément coupé par un direct, une fois la fenêtre passée.
     */
    public function removeExpired(int $stationId, string $now): int
    {
        return $this->db->transactional(function () use ($stationId, $now): int {
            $this->lock($stationId);
            $this->releaseLost($stationId);
            $ids = $this->db->fetchFirstColumn(
                'SELECT l.queue_id FROM portail_plan_queue l
                 JOIN portail_plan_item i ON i.station_id = l.station_id AND i.id = l.item_id
                 JOIN station_queue q ON q.id = l.queue_id
                 JOIN station s ON s.id = l.station_id
                 WHERE l.station_id = ? AND q.sent_to_autodj = 0 AND i.window_end < ?
                 AND (s.current_streamer_id IS NOT NULL OR NOT ' . self::STARTED . ')',
                [$stationId, $now]
            );
            $this->deleteQueueRows($ids);
            return count($ids);
        });
    }

    /** Fige le lien entre les lignes de file jouées et l'historique. */
    public function resolvePlays(int $stationId): void
    {
        $pairs = $this->db->fetchAllAssociative(
            'SELECT l.queue_id, h.id AS history_id,
                    TIMESTAMPDIFF(MICROSECOND, q.timestamp_played, h.timestamp_start) / 1000000 AS delay
             FROM portail_plan_queue l
             JOIN station_queue q ON q.id = l.queue_id AND q.is_played = 1
             JOIN song_history h ON h.station_id = l.station_id AND h.media_id = q.media_id
                 AND h.timestamp_start BETWEEN q.timestamp_played
                     AND DATE_ADD(q.timestamp_played, INTERVAL ' . PlayMatcher::TOLERANCE . ' SECOND)
             WHERE l.station_id = ? AND l.history_id IS NULL
             AND NOT EXISTS (SELECT 1 FROM portail_plan_queue o WHERE o.history_id = h.id)',
            [$stationId]
        );
        foreach (PlayMatcher::match($pairs) as $queueId => $historyId) {
            // IGNORE : `GET /plays` et la tâche de fond peuvent figer le même lien en même temps.
            $this->db->executeStatement(
                'UPDATE IGNORE portail_plan_queue SET history_id = ? WHERE queue_id = ? AND history_id IS NULL',
                [$historyId, $queueId]
            );
        }
    }

    /** @return list<PlanItem> émissions à suivre maintenant, dans l'ordre */
    public function currentShows(int $stationId, string $now): array
    {
        return array_map(PlanItem::fromRow(...), $this->db->fetchAllAssociative(
            "SELECT * FROM portail_plan_item
             WHERE station_id = :station AND kind = 'show'
             AND due_at <= DATE_ADD(:now, INTERVAL " . self::SHOW_NOTICE . " SECOND)
             AND window_end > DATE_SUB(:now, INTERVAL 1 HOUR)
             AND (show_state IS NULL OR show_state NOT IN ('live', 'ended'))
             ORDER BY due_at, id",
            ['station' => $stationId, 'now' => $now]
        ));
    }

    /**
     * Une émission occupe-t-elle l'antenne à cette heure ? Elle prend alors les écrans et chroniques souples à la
     * place de l'AutoDJ, sauf si sa tâche ne donne plus de nouvelles.
     */
    public function isHeldByShow(int $stationId, string $at, string $now): bool
    {
        return (bool)$this->db->fetchOne(
            "SELECT EXISTS (SELECT 1 FROM portail_plan_item
             WHERE station_id = :station AND kind = 'show' AND due_at <= :at AND window_end > :at
             AND ((show_state IS NULL AND :now < DATE_ADD(due_at, INTERVAL " . self::SHOW_SILENCE . " SECOND))
                 OR (show_state = 'open' AND show_state_at > DATE_SUB(:now, INTERVAL " . self::SHOW_SILENCE . ' SECOND))))',
            ['station' => $stationId, 'at' => $at, 'now' => $now]
        );
    }

    /** Un direct a-t-il eu lieu depuis l'heure prévue de cette émission ? */
    public function crossedLive(int $stationId, PlanItem $item, string $now): bool
    {
        return $now >= $item->dueAt && ($this->isLive($stationId) || (bool)$this->db->fetchOne(
            'SELECT EXISTS (SELECT 1 FROM station_streamer_broadcasts
             WHERE station_id = ? AND timestamp_start <= ? AND (timestamp_end IS NULL OR timestamp_end > ?))',
            [$stationId, $now, $item->dueAt]
        ));
    }

    public function setShowState(int $stationId, string $itemId, string $state): void
    {
        $this->db->executeStatement(
            'UPDATE portail_plan_item SET show_state = ?, show_state_at = UTC_TIMESTAMP() WHERE station_id = ? AND id = ?',
            [$state, $stationId, $itemId]
        );
    }

    /** @return list<array{itemId: string, state: string}> émissions de la veille au lendemain */
    public function showStates(int $stationId): array
    {
        return array_map(
            static fn(array $row): array => ['itemId' => (string)$row['id'], 'state' => (string)($row['show_state'] ?? ShowState::WAITING)],
            $this->db->fetchAllAssociative(
                "SELECT id, show_state FROM portail_plan_item WHERE station_id = ? AND kind = 'show'
                 AND window_end > DATE_SUB(UTC_TIMESTAMP(), INTERVAL 1 DAY)
                 AND due_at < DATE_ADD(UTC_TIMESTAMP(), INTERVAL 1 DAY) ORDER BY due_at, id",
                [$stationId]
            )
        );
    }

    /** Sons de l'émission encore présents dans AzuraCast, avec leur durée. */
    public function showList(int $stationId, PlanItem $item): ShowList
    {
        $lengths = $this->db->fetchAllKeyValue(
            'SELECT m.unique_id, m.length FROM station_media m
             JOIN station s ON s.media_storage_location_id = m.storage_location_id
             WHERE s.id = ? AND m.unique_id IN (?)',
            [$stationId, $item->media],
            [1 => ArrayParameterType::STRING]
        );
        $found = [];
        foreach ($item->media as $position => $id) {
            if (isset($lengths[$id])) {
                $found[$position] = (float)$lengths[$id];
            }
        }
        return new ShowList(count($item->media), $item->voices, $found);
    }

    /** @param bool $played ne compte que les sons vraiment commencés */
    public function nextShowPosition(int $stationId, string $itemId, bool $played): int
    {
        $last = $this->db->fetchOne(
            'SELECT MAX(position) FROM portail_plan_queue WHERE station_id = ? AND item_id = ?'
            . ($played ? ' AND history_id IS NOT NULL' : ''),
            [$stationId, $itemId]
        );
        return $last === null || $last === false ? 0 : (int)$last + 1;
    }

    /**
     * Oublie les sons confiés à la source des émissions et jamais commencés. Un écran redevient disponible pour
     * l'AutoDJ. Les heures strictes et les interventions, envoyées autrement, ne sont pas touchées.
     */
    public function discardUnplayed(int $stationId): void
    {
        $this->discard(array_map('intval', $this->db->fetchFirstColumn(
            "SELECT l.queue_id FROM portail_plan_queue l
             JOIN portail_plan_item i ON i.station_id = l.station_id AND i.id = l.item_id
             JOIN station_queue q ON q.id = l.queue_id
             WHERE l.station_id = ? AND l.history_id IS NULL AND i.mode = 'soft' AND i.kind <> 'voice_track'
             AND q.is_played = 1 AND q.timestamp_played IS NULL",
            [$stationId]
        )));
    }

    public function purge(int $stationId): void
    {
        $this->db->executeStatement(
            'DELETE i, l FROM portail_plan_item i
             LEFT JOIN portail_plan_queue l ON l.station_id = i.station_id AND l.item_id = i.id
             WHERE i.station_id = ? AND i.window_end < DATE_SUB(UTC_TIMESTAMP(), INTERVAL ' . self::KEEP_DAYS . ' DAY)',
            [$stationId]
        );
    }

    /** @return list<int> stations qui ont un plan */
    public function stations(): array
    {
        return array_map('intval', $this->db->fetchFirstColumn('SELECT DISTINCT station_id FROM portail_plan_item'));
    }

    /** Hors transaction : la ligne à verrouiller doit exister. */
    private function ensureState(int $stationId): void
    {
        $this->db->executeStatement(
            'INSERT IGNORE INTO portail_state (name, value) VALUES (?, ?), (?, ?)',
            [self::revisionKey($stationId), '0', self::hashKey($stationId), '']
        );
    }

    /** @return array<string, mixed>|null ligne de l'élément, avec `started` */
    private function find(int $stationId, string $id): ?array
    {
        return $this->db->fetchAssociative(
            'SELECT i.*, ' . self::STARTED . ' AS started FROM portail_plan_item i WHERE i.station_id = ? AND i.id = ?',
            [$stationId, $id]
        ) ?: null;
    }

    /** @param array<string, mixed> $row */
    private static function ensureNotStarted(array $row): void
    {
        if ($row['started']) {
            throw new PlanException(409, 'item_started', "Élément {$row['id']} déjà commencé.");
        }
    }

    /** @param list<string> $itemIds éléments non commencés, retirés de la file et du plan */
    private function remove(int $stationId, array $itemIds): void
    {
        if ($itemIds === []) {
            return;
        }
        $this->deleteQueueRows($this->db->fetchFirstColumn(
            'SELECT queue_id FROM portail_plan_queue WHERE station_id = ? AND item_id IN (?)',
            [$stationId, $itemIds],
            [1 => ArrayParameterType::STRING]
        ));
        $this->db->executeStatement(
            'DELETE FROM portail_plan_item WHERE station_id = ? AND id IN (?)',
            [$stationId, $itemIds],
            [1 => ArrayParameterType::STRING]
        );
    }

    /**
     * Ne touche que des lignes créées par le plugin et non remises à Liquidsoap.
     *
     * @param list<int|string> $queueIds
     */
    private function deleteQueueRows(array $queueIds): void
    {
        if ($queueIds === []) {
            return;
        }
        $types = [ArrayParameterType::INTEGER];
        $this->db->executeStatement('DELETE FROM station_queue WHERE sent_to_autodj = 0 AND id IN (?)', [$queueIds], $types);
        $this->db->executeStatement(
            'DELETE l FROM portail_plan_queue l LEFT JOIN station_queue q ON q.id = l.queue_id
             WHERE q.id IS NULL AND l.queue_id IN (?)',
            [$queueIds],
            $types
        );
    }

    /** @param list<string> $ids */
    private function ensureKnownMedia(int $stationId, array $ids): void
    {
        $known = $ids === [] ? [] : $this->db->fetchFirstColumn(
            'SELECT m.unique_id FROM station_media m
             JOIN station s ON s.media_storage_location_id = m.storage_location_id
             WHERE s.id = ? AND m.unique_id IN (?)',
            [$stationId, $ids],
            [1 => ArrayParameterType::STRING]
        );
        $unknown = array_values(array_diff($ids, $known));
        if ($unknown !== []) {
            throw new PlanException(422, 'unknown_media', 'Médias inconnus, le plan entier est refusé.', $unknown);
        }
    }

    private static function revisionKey(int $stationId): string
    {
        return "plan_revision:$stationId";
    }

    private static function hashKey(int $stationId): string
    {
        return "plan_hash:$stationId";
    }
}
