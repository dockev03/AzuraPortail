<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Controller;

/** Lecture bornée d'un corps de requête : jamais plus que la limite en mémoire. */
final class RequestBody
{
    /**
     * @param object $stream flux PSR-7
     * @return string au plus `$max` + 1 octets : au-delà de `$max`, le corps est à refuser
     */
    public static function read(object $stream, int $max): string
    {
        if ($stream->isSeekable()) {
            $stream->rewind();
        }
        $body = '';
        while (strlen($body) <= $max && !$stream->eof()) {
            $chunk = $stream->read($max + 1 - strlen($body));
            if ($chunk === '') {
                break;
            }
            $body .= $chunk;
        }
        return $body;
    }
}
