<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Plan;

/** Dialogue avec la source des émissions dans Liquidsoap (`liquidsoap/show.liq`). Pur. */
final class ShowCommand
{
    /** Musique, avec ses fondus. */
    public const SONG = 'c';
    /** Son joué en entier : écran, chronique. */
    public const SOUND = 's';
    public const VOICE = 'v';

    public static function open(PlanItem $item): string
    {
        return sprintf(
            'portail_show.open %s %d %d',
            $item->id,
            strtotime($item->dueAt . ' UTC'),
            strtotime($item->windowEnd . ' UTC')
        );
    }

    /**
     * @param int $position dernière position de l'émission dans ce groupe
     * @param non-empty-list<array{string, string}> $sounds nature et son annoté, dans l'ordre
     */
    public static function push(string $id, int $position, ?string $mix, array $sounds): string
    {
        return sprintf(
            'portail_show.push %s %d %s %s',
            $id,
            $position,
            $mix ?? '0:0:0',
            implode(' ', array_map(static fn(array $s): string => $s[0] . base64_encode($s[1]), $sounds))
        );
    }

    /**
     * Réponse de `portail_show.status`. Nul : la station ne connaît pas encore cette source, à redémarrer.
     *
     * @return ?array{id: string, state: string, position: int, count: int, reserve: int}
     */
    public static function status(string $response): ?array
    {
        if (preg_match('/^(\S+) (open|live|closed) (-?\d+) (\d+) (\d+)$/D', trim($response), $m) !== 1) {
            return null;
        }
        return ['id' => $m[1], 'state' => $m[2], 'position' => (int)$m[3], 'count' => (int)$m[4], 'reserve' => (int)$m[5]];
    }
}
