<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Tests;

use PHPUnit\Framework\TestCase;
use Plugin\AzuraPortail\QueuePage;

final class QueuePageTest extends TestCase
{
    private static function row(array $values = []): array
    {
        return $values + [
            'timestamp_played' => '2026-12-24 09:15:30.123456',
            'duration' => '210.6',
            'title' => 'Titre',
            'artist' => 'Artiste',
            'text' => 'Artiste - Titre',
            'plan_item_id' => null,
        ];
    }

    public function testRendLesHeuresEnUtcALaSeconde(): void
    {
        $item = QueuePage::build([self::row(['plan_item_id' => 'abc'])])['items'][0];

        self::assertSame('2026-12-24T09:15:30Z', $item['expectedAt']);
        self::assertSame(211, $item['durationSeconds']);
        self::assertSame('abc', $item['planItemId']);
    }

    public function testSansTitreLeTexteDAzuraCastSert(): void
    {
        $item = QueuePage::build([self::row(['title' => '', 'artist' => null])])['items'][0];

        self::assertSame('Artiste - Titre', $item['title']);
        self::assertNull($item['artist']);
    }

    public function testUneLigneSansHeureNEstPasDevinee(): void
    {
        self::assertSame(['items' => []], QueuePage::build([self::row(['timestamp_played' => null])]));
    }
}
