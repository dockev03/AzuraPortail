<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Audience;

use Doctrine\DBAL\Connection;

/** Réglages d'AzuraCast dont dépendent les statistiques, illisibles avec les droits du compte du portail. */
final class AudienceSettings
{
    public const ALL = 'all';

    /** @return array{level: string, keepDays: int} `keepDays` à 0 : conservation sans limite */
    public static function read(Connection $db): array
    {
        $row = $db->fetchAssociative('SELECT analytics, history_keep_days FROM settings LIMIT 1') ?: [];
        return [
            'level' => (string)($row['analytics'] ?? self::ALL),
            'keepDays' => (int)($row['history_keep_days'] ?? 60),
        ];
    }
}
