<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Plan;

use App\Event\Radio\WriteLiquidsoapConfiguration;
use App\Version;
use Plugin\AzuraPortail\Plugin;

final class VoiceTrackConfiguration
{
    /** Dans cet ordre : l'émission préparée s'appuie sur les interventions. */
    private const SCRIPTS = [
        __DIR__ . '/../../liquidsoap/voice-track.liq',
        __DIR__ . '/../../liquidsoap/show.liq',
    ];

    public function __construct(private readonly Version $version)
    {
    }

    /** Après le fondu AutoDJ (25), avant la priorité du direct (20). */
    public function source(WriteLiquidsoapConfiguration $event): void
    {
        if (!$this->enabled($event)) {
            return;
        }
        $scripts = array_map(file_get_contents(...), self::SCRIPTS);
        if (!in_array(false, $scripts, true)) {
            $event->appendBlock(implode("\n", $scripts));
        }
    }

    /** Le compteur invalide définitivement la source armée, y compris si elle est déjà prête. */
    public function live(WriteLiquidsoapConfiguration $event): void
    {
        if (!$this->enabled($event) || !$event->getStation()->enable_streamers) {
            return;
        }

        $event->appendBlock(<<<'LIQ'
            live.on_connect(synchronous=true, fun (_) -> begin
              portail_voice_live := true
              portail_voice_generation := portail_voice_generation() + 1
              portail_voice_occupied_until := 0.
            end)
            live.on_disconnect(synchronous=true, fun () -> begin
              portail_voice_live_until := time()
              portail_voice_live := false
            end)
            LIQ
        );
    }

    private function enabled(WriteLiquidsoapConfiguration $event): bool
    {
        return in_array($this->version->getVersion(), Plugin::TESTED_AZURACAST, true)
            && $event->getStation()->supportsAutoDjQueue()
            && array_filter(self::SCRIPTS, is_readable(...)) === self::SCRIPTS;
    }
}
