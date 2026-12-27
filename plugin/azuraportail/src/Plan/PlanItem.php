<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Plan;

/** Élément du plan, instants en UTC au format de la base (`Y-m-d H:i:s`). */
final class PlanItem
{
    public const SOFT = 'soft';
    public const STRICT = 'strict';
    public const VOICE_TRACK = 'voice_track';
    /** Titre d'une horloge musicale. */
    public const CLOCK = 'clock';

    /**
     * @param non-empty-list<string> $media identifiants uniques AzuraCast, dans l'ordre
     * @param ?string $mix calage d'un enchaînement (VT-05), `avance voix:avance suivant:baisse`, en ms et dB
     */
    public function __construct(
        public readonly string $id,
        public readonly string $kind,
        public readonly string $dueAt,
        public readonly string $windowEnd,
        public readonly string $mode,
        public readonly int $priority,
        public readonly array $media,
        public readonly ?string $mix = null,
    ) {
    }

    /** Titre d'un enchaînement choisi (VT-03) : de la musique, de part et d'autre de la voix. */
    public function isChosenSong(int $position): bool
    {
        return $this->kind === self::VOICE_TRACK && count($this->media) === 3 && $position !== 1;
    }

    /**
     * Un son supprimé depuis l'envoi du plan est sauté, sauf dans une intervention : la voix ne passe jamais
     * contre un autre titre.
     */
    public function canPlayWith(int $found): bool
    {
        return $found > 0 && ($this->kind !== self::VOICE_TRACK || $found === count($this->media));
    }

    /** @param array<string, mixed> $row ligne de `portail_plan_item` */
    public static function fromRow(array $row): self
    {
        return new self(
            (string)$row['id'],
            (string)$row['kind'],
            (string)$row['due_at'],
            (string)$row['window_end'],
            (string)$row['mode'],
            (int)$row['priority'],
            json_decode((string)$row['media'], true, 8, JSON_THROW_ON_ERROR),
            isset($row['mix']) ? (string)$row['mix'] : null,
        );
    }

    /** @return array<string, mixed> */
    public function toRow(): array
    {
        return [
            'id' => $this->id,
            'kind' => $this->kind,
            'due_at' => $this->dueAt,
            'window_end' => $this->windowEnd,
            'mode' => $this->mode,
            'priority' => $this->priority,
            'media' => json_encode($this->media, JSON_THROW_ON_ERROR),
            'mix' => $this->mix,
        ];
    }
}
