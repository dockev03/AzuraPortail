<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Tests;

use InvalidArgumentException;
use PHPUnit\Framework\Attributes\DataProvider;
use PHPUnit\Framework\TestCase;
use Plugin\AzuraPortail\Audience\AudienceWindows;

final class AudienceWindowsTest extends TestCase
{
    public function testLitDesPeriodesAvecOuSansDecalage(): void
    {
        self::assertSame([[1000, 2000], [2000, 3000]], AudienceWindows::parse('{"windows":[
            {"from":"1970-01-01T00:16:40Z","to":"1970-01-01T01:33:20+01:00"},
            {"from":"1970-01-01T00:33:20Z","to":"1970-01-01T00:50:00Z"}]}'));
    }

    #[DataProvider('refused')]
    public function testRefuseLeReste(string $body): void
    {
        $this->expectException(InvalidArgumentException::class);
        AudienceWindows::parse($body);
    }

    /** @return iterable<string, array{string}> */
    public static function refused(): iterable
    {
        $window = static fn(string $from, string $to): string => "{\"from\":\"$from\",\"to\":\"$to\"}";
        $day = $window('2027-01-11T00:00:00Z', '2027-01-12T00:00:00Z');
        yield 'illisible' => ['{'];
        yield 'nombre' => ['3'];
        yield 'vide' => ['{"windows":[]}'];
        yield 'sans fuseau' => ['{"windows":[' . $window('2027-01-11T00:00:00', '2027-01-12T00:00:00') . ']}'];
        yield 'date impossible' => ['{"windows":[' . $window('2027-02-30T00:00:00Z', '2027-03-04T00:00:00Z') . ']}'];
        yield 'fin avant début' => ['{"windows":[' . $window('2027-01-12T00:00:00Z', '2027-01-11T00:00:00Z') . ']}'];
        yield 'chevauchement' => ["{\"windows\":[$day,$day]}"];
        yield 'trop long' => ['{"windows":[' . $window('2027-01-01T00:00:00Z', '2027-02-03T00:00:00Z') . ']}'];
        yield 'trop de périodes' => ['{"windows":[' . implode(',', array_fill(0, 2001, $day)) . ']}'];
    }
}
