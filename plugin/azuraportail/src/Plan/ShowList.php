<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Plan;

/**
 * Émission voice-trackée (VT-08) : ce qui part ensemble à Liquidsoap. Pur. Une voix part avec le titre qui la
 * suit, et seulement si le titre qui la précède vient d'être accepté : elle ne passe jamais contre un autre.
 */
final class ShowList
{
    /**
     * @param array<int, ?string> $voices calage de chaque voix par position, `null` : à la suite
     * @param array<int, float> $lengths durée des sons trouvés, en secondes, par position
     */
    public function __construct(
        private readonly int $count,
        private readonly array $voices,
        private readonly array $lengths,
    ) {
    }

    public function isVoice(int $position): bool
    {
        return array_key_exists($position, $this->voices);
    }

    /**
     * @param bool $follows le son de la position précédente est le dernier accepté
     * @return list<int> positions à envoyer ensemble ; vide à la fin de la liste
     */
    public function next(int $from, bool $follows): array
    {
        for ($position = $from; $position < $this->count; $position++) {
            if (!$this->isVoice($position)) {
                if (isset($this->lengths[$position])) {
                    return [$position];
                }
            } elseif ($follows && isset($this->lengths[$position], $this->lengths[$position + 1])) {
                return [$position, $position + 1];
            }
            $follows = false;
        }
        return [];
    }

    /**
     * Éléments à passer à la jonction qui précède la partie `$to`, d'une émission enregistrée. Une partie absente
     * est sautée : ses coupures se retrouvent ici.
     *
     * @param list<array{after: int, item: string, notBefore: string}> $breaks
     * @param int $from première position pas encore envoyée
     * @param string $at heure de passage attendue ; plus tôt que `notBefore`, l'élément attend son heure
     * @return list<string>
     */
    public static function breaksBefore(array $breaks, int $from, int $to, string $at): array
    {
        return array_values(array_map(
            static fn(array $b): string => $b['item'],
            array_filter($breaks, static fn(array $b): bool => $b['after'] >= $from - 1 && $b['after'] < $to && $b['notBefore'] <= $at)
        ));
    }

    /** @param list<int> $positions */
    public function length(array $positions): float
    {
        return array_sum(array_map(fn(int $p): float => $this->lengths[$p] ?? 0.0, $positions));
    }

    /** Secondes, à partir de cette position, avant la prochaine jonction sans voix. Nul : il n'y en a plus. */
    public function secondsToFreeJoint(int $from): ?float
    {
        $seconds = 0.0;
        for ($position = $from; $position < $this->count; $position++) {
            if (!$this->isVoice($position) && !$this->isVoice($position - 1)) {
                return $seconds;
            }
            $seconds += $this->lengths[$position] ?? 0.0;
        }
        return null;
    }
}
