<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Tests;

use PHPUnit\Framework\Attributes\DataProvider;
use PHPUnit\Framework\TestCase;
use Plugin\AzuraPortail\Plan\ShowList;

final class ShowListTest extends TestCase
{
    /**
     * Titre, voix, titre, titre, voix, titre.
     *
     * @param list<int> $missing
     */
    private static function list(array $missing = []): ShowList
    {
        $lengths = array_diff_key([200.0, 20.0, 180.0, 210.0, 15.0, 190.0], array_flip($missing));
        return new ShowList(6, [1 => '3000:2000:-12', 4 => null], $lengths);
    }

    public function testUneVoixPartAvecLeTitreQuiLaSuit(): void
    {
        $list = self::list();

        self::assertSame([0], $list->next(0, false));
        self::assertSame([1, 2], $list->next(1, true));
        self::assertSame([3], $list->next(3, true));
        self::assertSame([4, 5], $list->next(4, true));
        self::assertSame([], $list->next(6, true));
    }

    public function testUneVoixNePasseJamaisContreUnAutreTitre(): void
    {
        // Titre d'avant pas joué, ou station redémarrée pendant lui.
        self::assertSame([2], self::list()->next(1, false));
        // Titre d'avant supprimé d'AzuraCast.
        self::assertSame([2], self::list([0])->next(0, true));
        // Titre d'après supprimé : la voix part avec lui, la suite continue.
        self::assertSame([3], self::list([2])->next(1, true));
        // Voix supprimée : les titres restent.
        self::assertSame([5], self::list([4])->next(4, true));
        self::assertSame([], self::list([5])->next(4, true));
    }

    public function testLaProchaineJonctionSansVoixEstAttendue(): void
    {
        $list = self::list();

        self::assertSame(200.0, $list->secondsToFreeJoint(1));
        self::assertSame(0.0, $list->secondsToFreeJoint(3));
        self::assertNull($list->secondsToFreeJoint(4));
        self::assertSame(200.0, $list->length([1, 2]));
    }

    /** @return iterable<string, array{int, int, string, list<string>}> */
    public static function joints(): iterable
    {
        yield 'avant la première partie' => [0, 0, '12:00:00', ['avant']];
        yield 'après la première, dans l\'ordre' => [1, 1, '12:30:00', ['a', 'b']];
        yield 'trop tôt pour le second' => [1, 1, '12:10:00', ['a']];
        yield 'après la deuxième, rien' => [2, 2, '12:40:00', []];
        yield 'deuxième partie absente : les deux coupures se suivent' => [1, 2, '12:30:00', ['a', 'b']];
        yield 'après la dernière' => [3, 3, '12:50:00', ['fin']];
    }

    /** @param list<string> $expected */
    #[DataProvider('joints')]
    public function testLesEcransDUneEmissionEnregistreePassentALeurCoupure(int $from, int $to, string $at, array $expected): void
    {
        $breaks = array_map(
            static fn(array $b): array => ['after' => $b[0], 'item' => $b[1], 'notBefore' => $b[2]],
            [[-1, 'avant', '11:55:00'], [0, 'a', '12:00:00'], [0, 'b', '12:20:00'], [2, 'fin', '12:00:00']]
        );

        self::assertSame($expected, ShowList::breaksBefore($breaks, $from, $to, $at));
    }
}
