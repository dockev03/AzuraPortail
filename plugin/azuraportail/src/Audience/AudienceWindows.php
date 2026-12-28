<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Audience;

use DateTimeImmutable;
use InvalidArgumentException;
use JsonException;

/** Périodes demandées à `POST /audience`, en secondes Unix : triées, sans chevauchement, fin exclue. */
final class AudienceWindows
{
    /** Un flash chaque heure pendant un mois en demande 744. */
    public const MAX_WINDOWS = 2000;
    /** Au large : autant de périodes en demandent moins de la moitié. */
    public const MAX_BYTES = 256 * 1024;
    /** Le mois est la plus longue période utile. */
    public const MAX_DAYS = 32;

    /**
     * @return non-empty-list<array{int, int}>
     * @throws InvalidArgumentException
     */
    public static function parse(string $body): array
    {
        if (strlen($body) > self::MAX_BYTES) {
            throw new InvalidArgumentException('Corps trop volumineux.');
        }
        try {
            $document = json_decode($body, true, 8, JSON_THROW_ON_ERROR);
        } catch (JsonException) {
            throw new InvalidArgumentException('Corps JSON illisible.');
        }
        $windows = is_array($document) ? ($document['windows'] ?? null) : null;
        if (!is_array($windows) || !array_is_list($windows) || $windows === []
            || count($windows) > self::MAX_WINDOWS) {
            throw new InvalidArgumentException('`windows` doit contenir de 1 à ' . self::MAX_WINDOWS . ' périodes.');
        }

        $parsed = [];
        $previous = null;
        foreach ($windows as $window) {
            $from = self::instant(is_array($window) ? ($window['from'] ?? null) : null);
            $to = self::instant(is_array($window) ? ($window['to'] ?? null) : null);
            if ($to <= $from || ($previous !== null && $from < $previous)) {
                throw new InvalidArgumentException('Les périodes doivent être triées et ne pas se chevaucher.');
            }
            $parsed[] = [$from, $to];
            $previous = $to;
        }
        if ($previous - $parsed[0][0] > self::MAX_DAYS * 86400) {
            throw new InvalidArgumentException('Les périodes couvrent plus de ' . self::MAX_DAYS . ' jours.');
        }
        return $parsed;
    }

    /** Fuseau obligatoire : une heure sans décalage serait ambiguë. */
    private static function instant(mixed $value): int
    {
        $format = 'Y-m-d\TH:i:sP';
        $instant = is_string($value) ? DateTimeImmutable::createFromFormat($format, $value) : false;
        // Sans ce contrôle, PHP accepte le 31 février et le reporte en mars.
        if ($instant === false || DateTimeImmutable::getLastErrors() !== false) {
            throw new InvalidArgumentException('Instant attendu : 2027-01-11T06:20:00Z.');
        }
        return $instant->getTimestamp();
    }
}
