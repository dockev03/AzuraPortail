<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail;

use DateTimeImmutable;
use DateTimeZone;

/**
 * Transforme des lignes de `song_history` en page de passages pour `GET /plays`.
 * Pur : aucune dépendance à AzuraCast, donc testable seul.
 */
final class PlayPage
{
    public const MAX_LIMIT = 500;

    /**
     * @param list<array<string, mixed>> $rows lignes de la station, `id` croissant, déjà plafonnées à la limite
     * @param int $lastStationId plus grand `id` de la station : seul son passage peut être en cours
     * @return array{cursor: string, plays: list<array<string, mixed>>}
     */
    public static function build(array $rows, int $after, int $lastStationId): array
    {
        $plays = [];
        $cursor = $after;

        foreach ($rows as $row) {
            $id = (int)$row['id'];

            if ($row['timestamp_end'] === null) {
                if ($id >= $lastStationId) {
                    // Passage en cours : livré une fois terminé, le curseur s'arrête avant.
                    break;
                }
                // Ligne jamais refermée alors qu'une autre a suivi : écartée, jamais devinée.
                $cursor = $id;
                continue;
            }

            $cursor = $id;
            $plays[] = [
                'historyId' => $id,
                'planItemId' => $row['plan_item_id'] ?? null,
                'mediaPosition' => isset($row['media_position']) ? (int)$row['media_position'] : null,
                'mediaId' => $row['media_unique_id'] ?? null,
                'startedAt' => self::instant((string)$row['timestamp_start']),
                'endedAt' => self::instant(self::end($row)),
                'listeners' => self::listeners($row),
                'live' => $row['streamer_id'] !== null,
            ];
        }

        return ['cursor' => (string)$cursor, 'plays' => $plays];
    }

    /** Lit un curseur reçu ; `null` si invalide. Absent ou vide : 0. */
    public static function parseCursor(?string $value): ?int
    {
        if ($value === null || $value === '') {
            return 0;
        }
        return ctype_digit($value) && strlen($value) <= 18 ? (int)$value : null;
    }

    public static function parseLimit(?string $value): int
    {
        if ($value === null || !ctype_digit($value) || (int)$value < 1) {
            return self::MAX_LIMIT;
        }
        return min((int)$value, self::MAX_LIMIT);
    }

    /**
     * AzuraCast ne referme un titre coupé par un direct qu'au retour de l'AutoDJ. La fin est ramenée à la
     * connexion de l'animateur, un peu avant la vraie bascule : jamais plus que ce qui a été diffusé.
     */
    private static function end(array $row): string
    {
        $end = (string)$row['timestamp_end'];
        $liveStart = $row['live_start'] ?? null;
        $isLiveTrack = $row['streamer_id'] !== null && ($row['media_unique_id'] ?? null) === null;
        if ($liveStart === null || $isLiveTrack) {
            return $end;
        }
        return max((string)$row['timestamp_start'], min($end, (string)$liveStart));
    }

    /** Les dates d'AzuraCast sont en UTC, avec des microsecondes ; le contrat n'a que les secondes. */
    private static function instant(string $value): string
    {
        return (new DateTimeImmutable($value, new DateTimeZone('UTC')))->format('Y-m-d\TH:i:s\Z');
    }

    private static function listeners(array $row): ?int
    {
        $value = $row['unique_listeners'] ?? $row['listeners_start'] ?? null;
        return $value === null ? null : (int)$value;
    }
}
