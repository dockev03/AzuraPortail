<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Plan;

use DateTimeImmutable;
use DateTimeZone;
use JsonException;
use Throwable;

/** Corps de `PUT /plan`, contrôlé. Pur : aucune dépendance à AzuraCast. */
final class PlanDocument
{
    private const KINDS = ['ad_break', 'segment', 'fallback', 'clock', PlanItem::VOICE_TRACK, PlanItem::SHOW];
    /** Bornes larges : 48 h de plan font quelques milliers d'éléments, un écran quelques dizaines de sons. */
    public const MAX_BYTES = 5 * 1024 * 1024;
    public const MAX_ITEMS = 5000;
    public const MAX_MEDIA = 500;
    public const MAX_MEDIA_ID = 64;
    private const UUID = '/^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/D';
    private const INSTANT = '/^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(\.\d{1,9})?(Z|[+-]\d\d:\d\d)$/D';

    /** @param array<string, PlanItem> $items par identifiant */
    private function __construct(
        public readonly int $revision,
        public readonly string $from,
        public readonly string $to,
        public readonly array $items,
    ) {
    }

    public static function parse(string $json): self
    {
        $data = self::decode($json);
        if (!is_array($data) || ($data['version'] ?? null) !== 1) {
            throw self::invalid('Version de plan inconnue.');
        }
        $revision = $data['revision'] ?? null;
        if (!is_int($revision) || $revision < 0) {
            throw self::invalid('Révision absente ou négative.');
        }
        $from = self::instant($data['from'] ?? null, 'from');
        $to = self::instant($data['to'] ?? null, 'to');
        if ($from >= $to) {
            throw self::invalid('La fenêtre est vide.');
        }
        if (!is_array($data['items'] ?? null) || !array_is_list($data['items'])) {
            throw self::invalid('Liste `items` absente.');
        }

        if (count($data['items']) > self::MAX_ITEMS) {
            throw self::invalid('Trop d\'éléments.');
        }

        $items = [];
        foreach ($data['items'] as $raw) {
            $item = self::item($raw);
            if (isset($items[$item->id])) {
                throw self::invalid("Élément {$item->id} en double.");
            }
            $items[$item->id] = $item;
        }

        return new self($revision, $from, $to, $items);
    }

    /** Corps de `PUT /plan/items/{id}`. */
    public static function parseItem(string $json, string $id): PlanItem
    {
        $item = self::item(self::decode($json));
        if ($item->id !== strtolower($id)) {
            throw self::invalid('Identifiant différent de celui de l\'adresse.');
        }
        return $item;
    }

    /** Empreinte du contenu, indépendante de la mise en forme et de l'ordre des éléments. */
    public function hash(): string
    {
        $items = $this->items;
        ksort($items);
        return hash('sha256', json_encode(
            [$this->from, $this->to, array_map(static fn(PlanItem $i): array => $i->toRow(), array_values($items))],
            JSON_THROW_ON_ERROR
        ));
    }

    /** @return list<string> */
    public function mediaIds(): array
    {
        $ids = [];
        foreach ($this->items as $item) {
            // Un son absent d'une émission est sauté : il ne fait pas refuser les deux heures.
            if ($item->kind !== PlanItem::SHOW) {
                array_push($ids, ...$item->media);
            }
        }
        return array_values(array_unique($ids));
    }

    private static function decode(string $json): mixed
    {
        if (strlen($json) > self::MAX_BYTES) {
            throw new PlanException(413, 'plan_too_large', 'Corps trop volumineux.');
        }
        try {
            return json_decode($json, true, 16, JSON_THROW_ON_ERROR);
        } catch (JsonException) {
            throw self::invalid('JSON illisible.');
        }
    }

    private static function item(mixed $raw): PlanItem
    {
        if (!is_array($raw)) {
            throw self::invalid('Élément mal formé.');
        }
        $id = is_string($raw['id'] ?? null) ? strtolower($raw['id']) : '';
        if (preg_match(self::UUID, $id) !== 1) {
            throw self::invalid('Identifiant d\'élément invalide.');
        }
        if (!in_array($raw['kind'] ?? null, self::KINDS, true)) {
            throw self::invalid("Élément $id : `kind` inconnu.");
        }
        $mode = $raw['mode'] ?? null;
        if ($mode !== PlanItem::SOFT && $mode !== PlanItem::STRICT) {
            throw self::invalid("Élément $id : `mode` inconnu.");
        }
        $dueAt = self::instant($raw['dueAt'] ?? null, 'dueAt');
        $windowEnd = self::instant($raw['windowEnd'] ?? null, 'windowEnd');
        if ($windowEnd < $dueAt) {
            throw self::invalid("Élément $id : la fenêtre finit avant l'heure prévue.");
        }
        $priority = $raw['priority'] ?? null;
        if (!is_int($priority) || abs($priority) > 1_000_000) {
            throw self::invalid("Élément $id : `priority` invalide.");
        }
        $media = $raw['media'] ?? null;
        if (!is_array($media) || $media === [] || !array_is_list($media)) {
            throw self::invalid("Élément $id : aucun média.");
        }
        if (count($media) > self::MAX_MEDIA) {
            throw self::invalid("Élément $id : trop de médias.");
        }
        if ($raw['kind'] === PlanItem::VOICE_TRACK && ($mode !== PlanItem::SOFT || !in_array(count($media), [1, 3], true))) {
            throw self::invalid("Élément $id : une intervention contient une voix, ou un titre, une voix et un titre, en mode souple.");
        }
        foreach ($media as $unique) {
            if (!is_string($unique) || $unique === '' || strlen($unique) > self::MAX_MEDIA_ID) {
                throw self::invalid("Élément $id : média invalide.");
            }
        }

        $voices = $raw['kind'] === PlanItem::SHOW ? self::voices($raw['voices'] ?? [], count($media), $mode, $id) : [];
        $breaks = $raw['kind'] === PlanItem::SHOW && isset($raw['breaks'])
            ? self::breaks($raw['breaks'], $voices, count($media), $id) : null;
        $isChain = $raw['kind'] === PlanItem::VOICE_TRACK && count($media) === 3;

        return new PlanItem(
            $id, $raw['kind'], $dueAt, $windowEnd, $mode, $priority, $media,
            $isChain ? self::mix($raw['mix'] ?? null) : null, $voices, $breaks
        );
    }

    /**
     * Voix d'une émission : chacune entre deux titres.
     *
     * @return array<int, ?string> calage par position, dans l'ordre
     */
    private static function voices(mixed $raw, int $count, string $mode, string $id): array
    {
        if ($mode !== PlanItem::SOFT || !is_array($raw) || !array_is_list($raw)) {
            throw self::invalid("Élément $id : une émission est en mode souple, avec une liste `voices`.");
        }
        $voices = [];
        foreach ($raw as $voice) {
            $position = is_array($voice) ? ($voice['position'] ?? null) : null;
            if (!is_int($position) || $position < 1 || $position >= $count - 1 || array_key_exists($position, $voices)) {
                throw self::invalid("Élément $id : position de voix invalide.");
            }
            $voices[$position] = self::mix($voice['mix'] ?? null);
        }
        ksort($voices);
        foreach (array_keys($voices) as $position) {
            if (array_key_exists($position + 1, $voices)) {
                throw self::invalid("Élément $id : deux voix de suite.");
            }
        }
        return $voices;
    }

    /**
     * Coupures d'une émission enregistrée, dans l'ordre de passage.
     *
     * @param array<int, ?string> $voices
     * @return list<array{after: int, item: string, notBefore: string}>
     */
    private static function breaks(mixed $raw, array $voices, int $count, string $id): array
    {
        if (!is_array($raw) || !array_is_list($raw) || $voices !== [] || count($raw) > self::MAX_MEDIA) {
            throw self::invalid("Élément $id : liste `breaks` invalide.");
        }
        $breaks = [];
        $last = -1;
        foreach ($raw as $break) {
            $after = is_array($break) ? ($break['after'] ?? null) : null;
            $item = is_array($break) && is_string($break['itemId'] ?? null) ? strtolower($break['itemId']) : '';
            if (!is_int($after) || $after < $last || $after >= $count || preg_match(self::UUID, $item) !== 1) {
                throw self::invalid("Élément $id : coupure invalide.");
            }
            $breaks[] = ['after' => $after, 'item' => $item, 'notBefore' => self::instant($break['notBefore'] ?? null, 'notBefore')];
            $last = $after;
        }
        return $breaks;
    }

    /**
     * Calage facultatif. Un calage mal formé est ignoré, jamais refusé : les trois sons passent alors à la
     * suite, plutôt que de laisser tout le plan de côté.
     */
    private static function mix(mixed $raw): ?string
    {
        $voice = is_array($raw) ? ($raw['voiceLeadMs'] ?? null) : null;
        $next = is_array($raw) ? ($raw['nextLeadMs'] ?? null) : null;
        $duck = is_array($raw) ? ($raw['musicDuckDb'] ?? null) : null;
        $isValid = is_int($voice) && is_int($next) && is_int($duck)
            && $voice >= 0 && $voice <= 86_400_000 && $next >= 0 && $next <= 86_400_000
            && $duck >= -24 && $duck <= 0;

        return $isValid ? "$voice:$next:$duck" : null;
    }

    private static function instant(mixed $value, string $field): string
    {
        if (!is_string($value) || preg_match(self::INSTANT, $value) !== 1) {
            throw self::invalid("`$field` doit être un instant ISO 8601 avec fuseau.");
        }
        try {
            return (new DateTimeImmutable($value))->setTimezone(new DateTimeZone('UTC'))->format('Y-m-d H:i:s');
        } catch (Throwable) {
            throw self::invalid("`$field` illisible.");
        }
    }

    private static function invalid(string $message): PlanException
    {
        return new PlanException(400, 'invalid_plan', $message);
    }
}
