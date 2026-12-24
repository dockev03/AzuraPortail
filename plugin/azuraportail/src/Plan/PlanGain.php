<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Plan;

/** Gain à poser sur un son du portail quand AutoCue règle le volume de la station. */
final class PlanGain
{
    /** Cible d'AutoCue (-14 LUFS) moins la cible par défaut du portail (-16 LUFS). */
    private const DECIBELS = 2;

    /** Seuls les fichiers déposés par le portail sont corrigés à sa cible. */
    private const ROOT = 'portail/';

    /** @param mixed $manual gain saisi dans AzuraCast sur le fichier : il l'emporte */
    public static function annotation(bool $autoCue, string $path, mixed $manual): ?string
    {
        return $autoCue && $manual === null && str_starts_with($path, self::ROOT)
            ? self::DECIBELS . ' dB'
            : null;
    }
}
