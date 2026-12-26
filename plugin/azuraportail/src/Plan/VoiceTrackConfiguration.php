<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Plan;

use App\Event\Radio\WriteLiquidsoapConfiguration;
use App\Version;
use Plugin\AzuraPortail\Plugin;

final class VoiceTrackConfiguration
{
    private const SCRIPT = __DIR__ . '/../../liquidsoap/voice-track.liq';

    public function __construct(private readonly Version $version)
    {
    }

    /** Après le fondu AutoDJ (25), avant la priorité du direct (20). */
    public function source(WriteLiquidsoapConfiguration $event): void
    {
        if ($this->enabled($event) && ($script = file_get_contents(self::SCRIPT)) !== false) {
            $event->appendBlock($script);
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
            && is_readable(self::SCRIPT);
    }
}
