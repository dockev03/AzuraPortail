<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Plan;

/** Commande envoyée à la source dédiée de Liquidsoap (`liquidsoap/voice-track.liq`). Pur. */
final class VoiceTrackCommand
{
    /**
     * @param float $length durée totale, en secondes
     * @param non-empty-list<string> $uris sons annotés par AzuraCast, dans l'ordre
     */
    public static function build(PlanItem $item, float $length, array $uris): string
    {
        $isChain = count($uris) > 1;
        $mix = $isChain ? $item->mix : null;
        return sprintf(
            'portail_voice.%s %d %d %d %s%s',
            $mix !== null ? 'mix' : ($isChain ? 'chain' : 'add'),
            strtotime($item->dueAt . ' UTC'),
            strtotime($item->windowEnd . ' UTC'),
            (int)ceil($length * 1000),
            $mix !== null ? "$mix " : '',
            // Les annotations contiennent des espaces : le base64 les sépare sans ambiguïté.
            $isChain ? implode(' ', array_map(base64_encode(...), $uris)) : $uris[0]
        );
    }

    /**
     * Station pas encore redémarrée après la mise à jour du plugin : son Liquidsoap ne connaît pas `mix`
     * et le refuse sans rien armer. Une réponse vide n'est pas un refus : l'ordre a pu passer.
     */
    public static function refusesMix(string $command, string $response): bool
    {
        return str_starts_with($command, 'portail_voice.mix ') && str_starts_with($response, 'ERROR');
    }
}
