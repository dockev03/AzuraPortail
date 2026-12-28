<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Plan;

/** État d'une émission voice-trackée, rendu par `health`. */
final class ShowState
{
    /** Pas encore prise en charge. */
    public const WAITING = 'waiting';
    /** La source la joue ou va la jouer. */
    public const OPEN = 'open';
    /** Arrêtée par un direct, sans reprise. */
    public const LIVE = 'live';
    /** La source ne répond pas ou n'existe pas : l'AutoDJ joue, nouvel essai chaque minute. */
    public const UNAVAILABLE = 'unavailable';
    public const ENDED = 'ended';
}
