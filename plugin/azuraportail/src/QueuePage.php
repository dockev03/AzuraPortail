<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail;

use DateTimeImmutable;
use DateTimeZone;

/**
 * Transforme des lignes de `station_queue` en réponse de `GET /queue`.
 * Pur : aucune dépendance à AzuraCast, donc testable seul.
 */
final class QueuePage
{
    public const MAX_ITEMS = 10;

    /**
     * @param list<array<string, mixed>> $rows lignes pas encore jouées, dans l'ordre de passage
     * @return array{items: list<array<string, mixed>>}
     */
    public static function build(array $rows): array
    {
        $items = [];
        foreach ($rows as $row) {
            // Sans heure estimée, la ligne n'est pas encore placée : jamais devinée.
            if ($row['timestamp_played'] === null) {
                continue;
            }
            $items[] = [
                'title' => self::text($row['title']) ?? self::text($row['text']),
                'artist' => self::text($row['artist']),
                'expectedAt' => (new DateTimeImmutable((string)$row['timestamp_played'], new DateTimeZone('UTC')))
                    ->format('Y-m-d\TH:i:s\Z'),
                'durationSeconds' => (int)round((float)($row['duration'] ?? 0)),
                'planItemId' => $row['plan_item_id'] ?? null,
            ];
        }
        return ['items' => $items];
    }

    private static function text(mixed $value): ?string
    {
        return $value === null || $value === '' ? null : (string)$value;
    }
}
