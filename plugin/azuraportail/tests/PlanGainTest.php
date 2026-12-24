<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Tests;

use PHPUnit\Framework\Attributes\DataProvider;
use PHPUnit\Framework\TestCase;
use Plugin\AzuraPortail\Plan\PlanGain;

final class PlanGainTest extends TestCase
{
    /** @return iterable<string, array{bool, string, mixed, ?string}> */
    public static function cas(): iterable
    {
        yield 'son du portail avec AutoCue' => [true, 'portail/a.flac', null, '2 dB'];
        yield 'sans AutoCue' => [false, 'portail/a.flac', null, null];
        yield 'titre de la bibliothèque' => [true, 'musique/a.mp3', null, null];
        yield 'dossier au nom voisin' => [true, 'portail-ancien/a.mp3', null, null];
        yield 'gain saisi dans AzuraCast' => [true, 'portail/a.flac', -3.0, null];
    }

    #[DataProvider('cas')]
    public function testLeGainNeVautQuePourLesSonsDuPortailSousAutoCue(
        bool $autoCue,
        string $path,
        mixed $manual,
        ?string $expected
    ): void {
        self::assertSame($expected, PlanGain::annotation($autoCue, $path, $manual));
    }
}
