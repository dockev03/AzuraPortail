<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Tests;

use PHPUnit\Framework\TestCase;
use Plugin\AzuraPortail\Plan\PlayMatcher;

final class PlayMatcherTest extends TestCase
{
    public function testLePlusProcheGagneEtChaqueLigneNeSertQuUneFois(): void
    {
        $pairs = [
            ['queue_id' => 1, 'history_id' => 10, 'delay' => '1.5'],
            ['queue_id' => 2, 'history_id' => 10, 'delay' => '0.003'],
            ['queue_id' => 1, 'history_id' => 11, 'delay' => '1.9'],
        ];
        self::assertSame([2 => 10, 1 => 11], PlayMatcher::match($pairs));
    }

    public function testUneHeureEstimeeNeProuveRien(): void
    {
        self::assertSame([], PlayMatcher::match([
            ['queue_id' => 1, 'history_id' => 10, 'delay' => '-0.5'],
            ['queue_id' => 1, 'history_id' => 11, 'delay' => '2.1'],
        ]));
    }
}
