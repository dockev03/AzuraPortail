<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Tests;

use PHPUnit\Framework\TestCase;
use Plugin\AzuraPortail\Plan\PlanItem;
use Plugin\AzuraPortail\Plan\VoiceTrackCommand;

final class VoiceTrackCommandTest extends TestCase
{
    /** @param non-empty-list<string> $media */
    private static function item(array $media, string $kind = PlanItem::VOICE_TRACK): PlanItem
    {
        return new PlanItem('id', $kind, '2027-01-11 06:20:00', '2027-01-11 06:25:00', PlanItem::SOFT, 40, $media);
    }

    public function testUneVoixSeuleGardeLaCommandeDOrigine(): void
    {
        self::assertSame(
            'portail_voice.add 1799648400 1799648700 7021 annotate:title="Une voix":media:v.mp3',
            VoiceTrackCommand::build(self::item(['v']), 7.0201, ['annotate:title="Une voix":media:v.mp3'])
        );
    }

    public function testUnEnchainementTransmetTroisSonsDansLOrdreSansAmbiguite(): void
    {
        $uris = ['annotate:title="L\'été, à \\"deux\\"":media:a b.mp3', 'annotate:title="Voix":media:v.mp3', 'media:c.mp3'];
        $parts = explode(' ', VoiceTrackCommand::build(self::item(['a', 'v', 'c']), 431.5, $uris));

        self::assertSame(['portail_voice.chain', '1799648400', '1799648700', '431500'], array_slice($parts, 0, 4));
        self::assertSame($uris, array_map(base64_decode(...), array_slice($parts, 4)));
    }

    public function testUnSonManquantAnnuleToutLEnchainement(): void
    {
        self::assertTrue(self::item(['a', 'v', 'c'])->canPlayWith(3));
        self::assertFalse(self::item(['a', 'v', 'c'])->canPlayWith(2));
        self::assertFalse(self::item(['v'])->canPlayWith(0));
        // Un écran continue de passer sans le spot supprimé.
        self::assertTrue(self::item(['a', 'b', 'c'], 'ad_break')->canPlayWith(2));
        self::assertFalse(self::item(['a'], 'ad_break')->canPlayWith(0));
    }

    public function testSeulsLesTitresDUnEnchainementSontDeLaMusique(): void
    {
        $chain = self::item(['a', 'v', 'c']);
        self::assertSame([true, false, true], array_map($chain->isChosenSong(...), [0, 1, 2]));
        self::assertFalse(self::item(['v'])->isChosenSong(0));
        self::assertFalse(self::item(['a', 'b', 'c'], 'ad_break')->isChosenSong(0));
    }

    public function testUnEnchainementCaleTransmetSonCalageAvantLesSons(): void
    {
        $item = new PlanItem(
            'id', PlanItem::VOICE_TRACK, '2027-01-11 06:20:00', '2027-01-11 06:25:00', PlanItem::SOFT, 40,
            ['a', 'v', 'c'], '3000:2000:-12'
        );
        $command = VoiceTrackCommand::build($item, 29.0, ['a.mp3', 'v.mp3', 'c.mp3']);
        $parts = explode(' ', $command);

        self::assertSame(['portail_voice.mix', '1799648400', '1799648700', '29000', '3000:2000:-12'], array_slice($parts, 0, 5));
        self::assertSame(['a.mp3', 'v.mp3', 'c.mp3'], array_map(base64_decode(...), array_slice($parts, 5)));
    }

    public function testSeulUnRefusFrancDuMelangeRepasseALaSuite(): void
    {
        $refus = 'ERROR: unknown command, type "help" to get a list of commands.';

        self::assertTrue(VoiceTrackCommand::refusesMix('portail_voice.mix 1 2 3', $refus));
        // Réponse perdue : l'ordre a pu passer, le renvoyer risquerait un doublon.
        self::assertFalse(VoiceTrackCommand::refusesMix('portail_voice.mix 1 2 3', ''));
        self::assertFalse(VoiceTrackCommand::refusesMix('portail_voice.mix 1 2 3', 'accepted'));
        self::assertFalse(VoiceTrackCommand::refusesMix('portail_voice.chain 1 2 3', $refus));
    }
}
