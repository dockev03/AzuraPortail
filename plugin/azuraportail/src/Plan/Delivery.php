<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Plan;

use Closure;

/**
 * Envois à Liquidsoap, un son après l'autre. Une réponse perdue ne dit pas que le son n'est pas parti :
 * tout son présenté est tenu pour envoyé. Mieux vaut un son manqué qu'un son diffusé deux fois.
 */
final class Delivery
{
    private int $attempted = 0;

    /** @param list<string> $tracks */
    public function send(array $tracks, Closure $enqueue): void
    {
        foreach ($tracks as $track) {
            $this->attempted++;
            $enqueue($track);
        }
    }

    /**
     * @template T
     * @param list<T> $rows dans l'ordre des envois
     * @return list<T> celles qui n'ont jamais été présentées
     */
    public function unsent(array $rows): array
    {
        return array_slice($rows, $this->attempted);
    }
}
