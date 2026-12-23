<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Tests;

use PHPUnit\Framework\TestCase;
use Plugin\AzuraPortail\PlayPage;

final class PlayPageTest extends TestCase
{
    private static function row(int $id, ?string $end, array $more = []): array
    {
        return $more + [
            'id' => $id,
            'timestamp_start' => '2026-12-23 17:48:47.239738',
            'timestamp_end' => $end,
            'unique_listeners' => 3,
            'listeners_start' => 1,
            'streamer_id' => null,
            'media_unique_id' => 'abc' . $id,
        ];
    }

    public function testPassageTermineEstLivreAuFormatDuContrat(): void
    {
        $page = PlayPage::build([self::row(7, '2026-12-23 17:49:04.203317')], 0, 7);

        self::assertSame('7', $page['cursor']);
        self::assertSame([
            'historyId' => 7,
            'planItemId' => null,
            'mediaPosition' => null,
            'mediaId' => 'abc7',
            'startedAt' => '2026-12-23T17:48:47Z',
            'endedAt' => '2026-12-23T17:49:04Z',
            'listeners' => 3,
            'live' => false,
        ], $page['plays'][0]);
    }

    public function testPassageEnCoursNEstPasLivreEtLeCurseurNAvancePasDessus(): void
    {
        $page = PlayPage::build([self::row(1, '2026-12-23 17:49:04'), self::row(2, null)], 0, 2);

        self::assertCount(1, $page['plays']);
        self::assertSame('1', $page['cursor']);
    }

    public function testSansNouveauPassageLeCurseurNeChangePas(): void
    {
        self::assertSame(['cursor' => '5', 'plays' => []], PlayPage::build([], 5, 5));
        self::assertSame(['cursor' => '5', 'plays' => []], PlayPage::build([self::row(6, null)], 5, 6));
    }

    public function testLigneNeJamaisRefermeeEstEcarteeSansBloquerLaSuite(): void
    {
        // Constat réel : après un redémarrage, une ligne peut rester sans fin alors que d'autres ont suivi.
        $page = PlayPage::build([
            self::row(6, null),
            self::row(7, '2026-12-23 17:51:14'),
            self::row(8, null),
        ], 5, 8);

        self::assertSame([7], array_column($page['plays'], 'historyId'));
        self::assertSame('7', $page['cursor']);
    }

    public function testDirectEtMediaInconnu(): void
    {
        $page = PlayPage::build([self::row(1, '2026-12-23 17:49:04', ['streamer_id' => 4, 'media_unique_id' => null, 'unique_listeners' => null])], 0, 1);

        self::assertTrue($page['plays'][0]['live']);
        self::assertNull($page['plays'][0]['mediaId']);
        self::assertSame(1, $page['plays'][0]['listeners']);
    }

    public function testRattachementAuPlan(): void
    {
        $page = PlayPage::build([self::row(1, '2026-12-23 17:49:04', ['plan_item_id' => 'x', 'media_position' => '0'])], 0, 1);

        self::assertSame('x', $page['plays'][0]['planItemId']);
        self::assertSame(0, $page['plays'][0]['mediaPosition']);
    }

    public function testPassageCoupeParUnDirectFinitALaConnexion(): void
    {
        // Constat réel : AzuraCast ne referme la ligne qu'au retour de l'AutoDJ.
        $page = PlayPage::build([
            self::row(1, '2026-12-23 17:59:04.0', ['live_start' => '2026-12-23 17:48:50.5']),
            // Commencé entre la connexion et la bascule : AzuraCast l'attribue déjà à l'animateur.
            self::row(2, '2026-12-23 17:59:04.0', ['streamer_id' => 1, 'live_start' => '2026-12-23 17:48:45.0']),
            // Vrai titre du direct : sa fin est la sienne.
            self::row(3, '2026-12-23 17:59:04.0', ['streamer_id' => 1, 'media_unique_id' => null, 'live_start' => '2026-12-23 17:48:45.0']),
        ], 0, 3);

        self::assertSame(
            ['2026-12-23T17:48:50Z', '2026-12-23T17:48:47Z', '2026-12-23T17:59:04Z'],
            array_column($page['plays'], 'endedAt')
        );
    }

    public function testCurseurEtLimite(): void
    {
        self::assertSame(0, PlayPage::parseCursor(null));
        self::assertSame(0, PlayPage::parseCursor(''));
        self::assertSame(918233, PlayPage::parseCursor('918233'));
        self::assertNull(PlayPage::parseCursor('-1'));
        self::assertNull(PlayPage::parseCursor('abc'));
        self::assertNull(PlayPage::parseCursor('99999999999999999999'));

        self::assertSame(500, PlayPage::parseLimit(null));
        self::assertSame(500, PlayPage::parseLimit('9999'));
        self::assertSame(500, PlayPage::parseLimit('0'));
        self::assertSame(10, PlayPage::parseLimit('10'));
    }
}
