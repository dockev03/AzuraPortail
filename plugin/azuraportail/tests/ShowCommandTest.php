<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Tests;

use PHPUnit\Framework\TestCase;
use Plugin\AzuraPortail\Plan\PlanItem;
use Plugin\AzuraPortail\Plan\ShowCommand;

final class ShowCommandTest extends TestCase
{
    public function testLesSonsPartentAvecLeurNatureEtLeCalage(): void
    {
        $command = ShowCommand::push('id', 5, '3000:2000:-12', [['v', 'annotate:title="Voix à deux":media:a b.mp3'], ['c', 'media:c.mp3']]);
        $parts = explode(' ', $command);

        self::assertSame(['portail_show.push', 'id', '5', '3000:2000:-12'], array_slice($parts, 0, 4));
        self::assertSame(['v', 'c'], array_map(static fn(string $p): string => $p[0], array_slice($parts, 4)));
        self::assertSame('annotate:title="Voix à deux":media:a b.mp3', base64_decode(substr($parts[4], 1)));
        self::assertStringContainsString(' 0:0:0 s', ShowCommand::push('id', 2, null, [['s', 'media:p.mp3']]));
    }

    public function testLOuvertureDonneLesBornesDuCreneau(): void
    {
        $item = new PlanItem('id', PlanItem::SHOW, '2027-01-11 06:20:00', '2027-01-11 08:20:00', PlanItem::SOFT, 30, ['a']);

        self::assertSame('portail_show.open id 1799648400 1799655600', ShowCommand::open($item));
    }

    public function testUneStationPasRedemarreeSeReconnait(): void
    {
        self::assertNull(ShowCommand::status('ERROR: unknown command, type "help" to get a list of commands.'));
        self::assertNull(ShowCommand::status(''));
        self::assertSame(
            ['id' => 'id', 'state' => 'open', 'position' => 6, 'count' => 7, 'reserve' => 89],
            ShowCommand::status("id open 6 7 89\n")
        );
        self::assertSame(-1, ShowCommand::status('- closed -1 0 0')['position'] ?? null);
    }
}
