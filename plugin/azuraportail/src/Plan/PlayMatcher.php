<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Plan;

/**
 * Rattache les lignes de file jouées aux lignes d'historique. Pur.
 *
 * AzuraCast horodate la ligne de file (`timestamp_played`) puis crée la ligne d'historique quelques
 * millisecondes après, mais ne garde aucun lien. Une ligne sautée porte une heure estimée : elle n'a pas
 * de passage à cette heure et reste donc sans preuve.
 */
final class PlayMatcher
{
    /** Retard toléré entre la ligne de file et celle de l'historique, en secondes. */
    public const TOLERANCE = 2;

    /**
     * @param list<array{queue_id: int|string, history_id: int|string, delay: int|float|string}> $pairs même son,
     *        `delay` = début du passage moins heure de jeu de la file, en secondes
     * @return array<int, int> queue_id => history_id, chacun utilisé une seule fois, le plus proche d'abord
     */
    public static function match(array $pairs): array
    {
        $pairs = array_filter(
            $pairs,
            static fn(array $p): bool => (float)$p['delay'] >= 0 && (float)$p['delay'] <= self::TOLERANCE
        );
        usort($pairs, static fn(array $a, array $b): int => (float)$a['delay'] <=> (float)$b['delay']);

        $matches = [];
        $used = [];
        foreach ($pairs as $pair) {
            $queue = (int)$pair['queue_id'];
            $history = (int)$pair['history_id'];
            if (isset($matches[$queue]) || isset($used[$history])) {
                continue;
            }
            $matches[$queue] = $history;
            $used[$history] = true;
        }
        return $matches;
    }
}
