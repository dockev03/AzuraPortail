<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Audience;

/**
 * Additionne les lignes de `listener` sur une ou plusieurs périodes (PIL-06).
 * Seuls des totaux en sortent : ni adresse IP, ni empreinte, ni texte du navigateur.
 * Pur : aucune dépendance à AzuraCast, donc testable seul.
 */
final class AudienceSummary
{
    /** L'enregistreur de l'archive du portail (PIL-04) : jamais un auditeur. */
    public const RECORDER_AGENT = 'AzuraPortail-Archive';

    /** @var array<string, array{connections: int, seconds: int, until: int, traits: int}> */
    private array $listeners = [];

    /** @var array<string, int> */
    private array $traitIds = [];

    /** @var list<array<string, mixed>> */
    private array $traits = [];

    private int $firstWindow = 0;

    /** @param non-empty-list<array{int, int}> $windows triées, sans chevauchement */
    public function __construct(private readonly array $windows)
    {
    }

    /**
     * @param array<string, mixed> $row ligne de `listener`, dans l'ordre de `started`. `ended` nul : encore connecté,
     *     compté jusqu'à la fin de la période.
     */
    public function add(array $row): void
    {
        $start = (int)$row['started'];
        $end = $row['ended'] === null ? PHP_INT_MAX : (int)$row['ended'];

        // Les lignes arrivent triées : une période finie avant celle-ci ne servira plus.
        while (isset($this->windows[$this->firstWindow]) && $this->windows[$this->firstWindow][1] <= $start) {
            $this->firstWindow++;
        }

        $key = (string)$row['listener'];
        // La même personne sur deux points de montage n'écoute pas deux fois plus longtemps.
        $from = max($start, $this->listeners[$key]['until'] ?? 0);
        $seconds = 0;
        $heard = false;
        for ($i = $this->firstWindow; isset($this->windows[$i]) && ($i === $this->firstWindow || $this->windows[$i][0] < $end); $i++) {
            [$windowStart, $windowEnd] = $this->windows[$i];
            if ($start < $windowEnd && ($end > $windowStart || $start >= $windowStart)) {
                $heard = true;
                $seconds += max(0, min($end, $windowEnd) - max($from, $windowStart));
            }
        }
        if (!$heard) {
            return;
        }

        $this->listeners[$key] ??= [
            'connections' => 0, 'seconds' => 0, 'until' => 0, 'traits' => $this->traitsOf($row),
        ];
        $this->listeners[$key]['connections']++;
        $this->listeners[$key]['seconds'] += $seconds;
        $this->listeners[$key]['until'] = max($this->listeners[$key]['until'], $end);
    }

    /** @return array{totals: array<string, int>, bots: array<string, int>, breakdown: list<array<string, mixed>>} */
    public function result(): array
    {
        $empty = ['listeners' => 0, 'connections' => 0, 'seconds' => 0];
        $totals = $bots = $empty;
        $byTraits = [];
        foreach ($this->listeners as $listener) {
            $byTraits[$listener['traits']] ??= $empty;
            self::count($byTraits[$listener['traits']], 1, $listener['connections'], $listener['seconds']);
        }

        $groups = [];
        foreach ($byTraits as $id => $sum) {
            $traits = $this->traits[$id];
            if ($traits['bot']) {
                self::count($bots, ...array_values($sum));
                $lines = [['bot', null, null, $traits['client']]];
            } else {
                self::count($totals, ...array_values($sum));
                $lines = [
                    ['country', null, null, $traits['country']],
                    ['region', $traits['country'], null, $traits['region']],
                    ['city', $traits['country'], $traits['region'], $traits['city']],
                    ['device', null, null, $traits['device']],
                    ['os', null, null, $traits['os']],
                    ['client', null, null, $traits['client']],
                ];
            }
            foreach ($lines as [$dimension, $country, $region, $value]) {
                $key = json_encode([$dimension, $country, $region, $value], JSON_THROW_ON_ERROR);
                $groups[$key] ??= [
                    'dimension' => $dimension, 'country' => $country, 'region' => $region, 'value' => $value, ...$empty,
                ];
                self::count($groups[$key], ...array_values($sum));
            }
        }

        $breakdown = array_values($groups);
        usort($breakdown, static fn(array $a, array $b): int => [$a['dimension'], -$a['listeners'], $a['value']]
            <=> [$b['dimension'], -$b['listeners'], $b['value']]);
        return ['totals' => $totals, 'bots' => $bots, 'breakdown' => $breakdown];
    }

    /**
     * « Chrome Mobile 130.0, Android » donne « Chrome Mobile » : les versions changent sans cesse et rendraient
     * les années incomparables. Le système a sa propre ligne.
     */
    public static function clientName(?string $client, bool $bot): string
    {
        $name = trim((string)$client);
        if (!$bot) {
            $name = preg_replace('/(?:\s+[\d.]*)?,[^,]*$/', '', $name) ?? $name;
        }
        return $name === 'Unknown Browser' ? '' : trim($name);
    }

    private static function count(array &$sum, int $listeners, int $connections, int $seconds): void
    {
        $sum['listeners'] += $listeners;
        $sum['connections'] += $connections;
        $sum['seconds'] += $seconds;
    }

    /** Vide : AzuraCast ne sait pas (adresse privée, client inconnu). */
    private function traitsOf(array $row): int
    {
        $bot = (bool)$row['device_is_bot'];
        $traits = [
            'bot' => $bot,
            'client' => self::clientName($row['device_client'], $bot),
            'country' => (string)$row['location_country'],
            'region' => (string)$row['location_region'],
            'city' => (string)$row['location_city'],
            'device' => match (true) {
                (bool)$row['device_is_mobile'] => 'mobile',
                (bool)$row['device_is_browser'] => 'desktop',
                default => 'player',
            },
            'os' => (string)$row['device_os_family'] === 'Unknown' ? '' : (string)$row['device_os_family'],
        ];
        $key = json_encode($traits, JSON_THROW_ON_ERROR | JSON_INVALID_UTF8_SUBSTITUTE);
        if (!isset($this->traitIds[$key])) {
            $this->traitIds[$key] = count($this->traits);
            $this->traits[] = $traits;
        }
        return $this->traitIds[$key];
    }
}
