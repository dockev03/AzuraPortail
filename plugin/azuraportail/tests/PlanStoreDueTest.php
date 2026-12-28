<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Tests;

use PHPUnit\Framework\Attributes\DataProvider;
use Plugin\AzuraPortail\Plan\PlanStore;

final class PlanStoreDueTest extends MariaDbCase
{
    /** @return iterable<string, array{?string, ?string, int}> */
    public static function broadcasts(): iterable
    {
        yield 'aucun direct' => [null, null, 1];
        yield 'direct en cours' => ['2026-06-10 11:30:00', null, 0];
        yield 'direct fini après l\'heure prévue' => ['2026-06-10 11:30:00', '2026-06-10 12:05:00', 0];
        yield 'direct fini avant l\'heure prévue' => ['2026-06-10 11:00:00', '2026-06-10 11:45:00', 1];
    }

    #[DataProvider('broadcasts')]
    public function testAVoiceTrackIsNotDueOverALiveBroadcast(?string $start, ?string $end, int $due): void
    {
        $this->addItem('voice_track');
        if ($start !== null) {
            $this->db->insert(
                'station_streamer_broadcasts',
                ['station_id' => 1, 'timestamp_start' => $start, 'timestamp_end' => $end]
            );
        }

        self::assertCount($due, (new PlanStore($this->db))->due(1, '2026-06-10 12:10:00', 'soft', PlanStore::LANE_VOICE));
    }
}
