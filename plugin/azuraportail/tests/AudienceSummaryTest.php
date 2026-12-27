<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Tests;

use PHPUnit\Framework\Attributes\DataProvider;
use PHPUnit\Framework\TestCase;
use Plugin\AzuraPortail\Audience\AudienceSummary;

final class AudienceSummaryTest extends TestCase
{
    public function testCoupeLesEcoutesAuxBornesEtCompteLesConnexionsOuvertes(): void
    {
        $result = self::summary([[100, 200]], [
            self::row('a', 50, 150),
            self::row('b', 90, 100), // finie quand la période commence
            self::row('c', 180, null),
            self::row('d', 200, 300), // commence quand elle finit
        ]);
        self::assertSame(['listeners' => 2, 'connections' => 2, 'seconds' => 70], $result['totals']);
    }

    public function testUnAuditeurRevenuCompteUneFoisEtDeuxEcoutes(): void
    {
        $result = self::summary([[0, 100]], [self::row('a', 10, 20), self::row('a', 50, 70)]);
        self::assertSame(['listeners' => 1, 'connections' => 2, 'seconds' => 30], $result['totals']);
    }

    public function testDeuxMontagesEnMemeTempsNeDoublentPasLaDuree(): void
    {
        $result = self::summary([[0, 100]], [self::row('a', 10, 50), self::row('a', 20, 60)]);
        self::assertSame(50, $result['totals']['seconds']);
    }

    public function testUneEcouteAChevalSurPlusieursPeriodesNeCompteQueDedans(): void
    {
        $windows = [[0, 10], [20, 30], [40, 50]];
        $result = self::summary($windows, [
            self::row('a', 5, 45),
            self::row('b', 12, 18), // entre deux périodes
            self::row('c', 25, 28),
        ]);
        self::assertSame(['listeners' => 2, 'connections' => 2, 'seconds' => 23], $result['totals']);
    }

    public function testLesRobotsSontAPart(): void
    {
        $bot = self::row('r', 0, 10, ['device_is_bot' => 1, 'device_client' => 'Googlebot (Search bot)']);
        $result = self::summary([[0, 100]], [$bot, self::row('a', 0, 20)]);
        self::assertSame(['listeners' => 1, 'connections' => 1, 'seconds' => 20], $result['totals']);
        self::assertSame(['listeners' => 1, 'connections' => 1, 'seconds' => 10], $result['bots']);
        self::assertSame(['Googlebot (Search bot)'], self::values($result, 'bot'));
        self::assertSame(['FR'], self::values($result, 'country'));
    }

    public function testChaqueDimensionRetrouveLeTotalEtGardeLInconnu(): void
    {
        $unknown = ['location_country' => null, 'location_region' => null, 'location_city' => null,
            'device_is_mobile' => 0, 'device_is_browser' => 0, 'device_os_family' => null,
            'device_client' => 'VLC 3.0, Unknown OS'];
        $result = self::summary([[0, 100]], [self::row('a', 0, 10), self::row('b', 0, 20), self::row('c', 0, 40, $unknown)]);

        foreach (['country', 'region', 'city', 'device', 'os', 'client'] as $dimension) {
            $lines = array_filter($result['breakdown'], static fn(array $l): bool => $l['dimension'] === $dimension);
            self::assertSame(3, array_sum(array_column($lines, 'listeners')), $dimension);
            self::assertSame(70, array_sum(array_column($lines, 'seconds')), $dimension);
        }
        self::assertSame(['FR', ''], self::values($result, 'country'));
        self::assertSame(['mobile', 'player'], self::values($result, 'device'));
        self::assertContains(['dimension' => 'city', 'country' => 'FR', 'region' => 'Normandy', 'value' => 'Caen',
            'listeners' => 2, 'connections' => 2, 'seconds' => 30], $result['breakdown']);
    }

    public function testRienDePersonnelNeSort(): void
    {
        $json = json_encode(self::summary([[0, 100]], [self::row('empreinte-secrete', 0, 10)]), JSON_THROW_ON_ERROR);
        self::assertStringNotContainsString('empreinte', $json);
    }

    #[DataProvider('clients')]
    public function testRetireLaVersionEtLeSysteme(?string $client, bool $bot, string $expected): void
    {
        self::assertSame($expected, AudienceSummary::clientName($client, $bot));
    }

    /** @return list<array{?string, bool, string}> formes relevées sur la 0.24.3 */
    public static function clients(): array
    {
        return [
            ['Chrome Mobile 130.0, Android', false, 'Chrome Mobile'],
            ['Winamp , Unknown OS', false, 'Winamp'],
            ['VLC 3.0, Unknown OS', false, 'VLC'],
            ['Unknown Browser 0.00, Unknown OS', false, ''],
            ['Googlebot (Search bot)', true, 'Googlebot (Search bot)'],
            [null, false, ''],
        ];
    }

    private static function summary(array $windows, array $rows): array
    {
        usort($rows, static fn(array $a, array $b): int => $a['started'] <=> $b['started']);
        $summary = new AudienceSummary($windows);
        foreach ($rows as $row) {
            $summary->add($row);
        }
        return $summary->result();
    }

    private static function values(array $result, string $dimension): array
    {
        return array_column(
            array_filter($result['breakdown'], static fn(array $l): bool => $l['dimension'] === $dimension),
            'value'
        );
    }

    private static function row(string $listener, int $started, ?int $ended, array $other = []): array
    {
        return [...[
            'listener' => $listener, 'started' => $started, 'ended' => $ended,
            'device_client' => 'Chrome Mobile 130.0, Android', 'device_is_browser' => 1, 'device_is_mobile' => 1,
            'device_is_bot' => 0, 'device_os_family' => 'Android',
            'location_country' => 'FR', 'location_region' => 'Normandy', 'location_city' => 'Caen',
        ], ...$other];
    }
}
