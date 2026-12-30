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
    /** Émission voice-trackée préparée (VT-08). */
    public const SHOW = 'show';

    /**
     * @param non-empty-list<string> $media identifiants uniques AzuraCast, dans l'ordre
     * @param ?string $mix calage d'un enchaînement (VT-05), `avance voix:avance suivant:baisse`, en ms et dB
     * @param array<int, ?string> $voices voix d'une émission par position, avec leur calage ; `null` : à la suite
     * @param null|list<array{after: int, item: string, notBefore: string}> $breaks émission enregistrée (PAD-04) :
     *     écran ou chronique à passer après une partie, `-1` pour avant la première ; `null` : pas une telle émission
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
        public readonly array $voices = [],
        public readonly ?array $breaks = null,
    ) {
    }

    /** Émission enregistrée au studio : ses parties sont jouées en entier, rien ne s'y glisse hors des coupures. */
    public function isRecorded(): bool
    {
        return $this->breaks !== null;
    }

    /** Titre d'un enchaînement choisi (VT-03) ou d'une émission préparée (VT-08) : de la musique autour des voix. */
    public function isChosenSong(int $position): bool
    {
        if ($this->kind === self::SHOW) {
            return !$this->isRecorded() && !array_key_exists($position, $this->voices);
        }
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
            isset($row['voices']) ? json_decode((string)$row['voices'], true, 8, JSON_THROW_ON_ERROR) : [],
            isset($row['breaks']) ? json_decode((string)$row['breaks'], true, 8, JSON_THROW_ON_ERROR) : null,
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
            'voices' => $this->voices === [] ? null : json_encode((object)$this->voices, JSON_THROW_ON_ERROR),
            'breaks' => $this->breaks === null ? null : json_encode($this->breaks, JSON_THROW_ON_ERROR),
        ];
    }
}
