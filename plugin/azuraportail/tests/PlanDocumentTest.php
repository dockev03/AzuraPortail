<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Tests;

use PHPUnit\Framework\Attributes\DataProvider;
use PHPUnit\Framework\TestCase;
use Plugin\AzuraPortail\Plan\PlanDocument;
use Plugin\AzuraPortail\Plan\PlanException;

final class PlanDocumentTest extends TestCase
{
    private const ID = '0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10';

    private static function item(array $more = []): array
    {
        return $more + [
            'id' => self::ID,
            'kind' => 'ad_break',
            'dueAt' => '2027-01-11T06:20:00Z',
            'windowEnd' => '2027-01-11T06:35:00Z',
            'mode' => 'soft',
            'priority' => 80,
            'media' => ['a', 'b'],
        ];
    }

    private static function plan(array $items, array $more = []): string
    {
        return json_encode($more + [
            'version' => 1,
            'revision' => 1842,
            'from' => '2027-01-11T05:00:00Z',
            'to' => '2027-01-13T05:00:00Z',
            'items' => $items,
        ]);
    }

    public function testLitLePlanDuContratEnUtc(): void
    {
        // Le portail écrit un décalage et jusqu'à sept décimales.
        $plan = PlanDocument::parse(self::plan([self::item(['dueAt' => '2027-01-11T07:20:00.1234567+01:00'])]));

        self::assertSame(1842, $plan->revision);
        self::assertSame('2027-01-11 05:00:00', $plan->from);
        self::assertSame('2027-01-11 06:20:00', $plan->items[self::ID]->dueAt);
        self::assertSame(['a', 'b'], $plan->mediaIds());
    }

    public function testEmpreinteIndependanteDeLOrdreDesElementsPasDesSons(): void
    {
        $other = self::item(['id' => str_replace('0194', '0195', self::ID)]);
        $a = PlanDocument::parse(self::plan([self::item(), $other]));
        $b = PlanDocument::parse(self::plan([$other, self::item()]));
        $c = PlanDocument::parse(self::plan([self::item(['media' => ['b', 'a']]), $other]));

        self::assertSame($a->hash(), $b->hash());
        self::assertNotSame($a->hash(), $c->hash());
    }

    public function testAccepteLesDeuxModes(): void
    {
        foreach (['soft', 'strict'] as $mode) {
            $plan = PlanDocument::parse(self::plan([self::item(['mode' => $mode])]));
            self::assertSame($mode, $plan->items[self::ID]->mode);
        }
    }

    public function testElementSeulAvecLIdentifiantDeLAdresse(): void
    {
        $json = json_encode(self::item(['mode' => 'strict']));

        self::assertSame(self::ID, PlanDocument::parseItem($json, strtoupper(self::ID))->id);

        $this->expectException(PlanException::class);
        PlanDocument::parseItem($json, str_replace('0194', '0195', self::ID));
    }

    public function testUneInterventionSoupleContientUnMedia(): void
    {
        $item = self::item(['kind' => 'voice_track', 'media' => ['a']]);
        $plan = PlanDocument::parse(self::plan([$item]));

        self::assertSame('voice_track', $plan->items[self::ID]->kind);
        self::assertSame(['a'], $plan->mediaIds());
    }

    public function testUnEnchainementContientTitreVoixTitreDansLOrdre(): void
    {
        $item = self::item(['kind' => 'voice_track', 'media' => ['titre', 'voix', 'suivant']]);

        self::assertSame(['titre', 'voix', 'suivant'], PlanDocument::parse(self::plan([$item]))->items[self::ID]->media);
    }

    public static function invalid(): iterable
    {
        yield 'enchaînement sans titre suivant' =>
            [self::plan([self::item(['kind' => 'voice_track', 'media' => ['a', 'b']])]), 400, 'invalid_plan'];
        yield 'enchaînement trop long' =>
            [self::plan([self::item(['kind' => 'voice_track', 'media' => ['a', 'b', 'c', 'd']])]), 400, 'invalid_plan'];
        yield 'enchaînement strict' =>
            [self::plan([self::item(['kind' => 'voice_track', 'mode' => 'strict', 'media' => ['a', 'b', 'c']])]), 400, 'invalid_plan'];
        yield 'json' => ['{', 400, 'invalid_plan'];
        yield 'version' => [self::plan([], ['version' => 2]), 400, 'invalid_plan'];
        yield 'révision' => [self::plan([], ['revision' => '5']), 400, 'invalid_plan'];
        yield 'fenêtre' => [self::plan([], ['to' => '2027-01-11T05:00:00Z']), 400, 'invalid_plan'];
        yield 'sans fuseau' => [self::plan([], ['from' => '2027-01-11T04:00:00']), 400, 'invalid_plan'];
        yield 'éléments' => [self::plan([], ['items' => null]), 400, 'invalid_plan'];
        yield 'identifiant' => [self::plan([self::item(['id' => 'x'])]), 400, 'invalid_plan'];
        yield 'doublon' => [self::plan([self::item(), self::item()]), 400, 'invalid_plan'];
        yield 'type' => [self::plan([self::item(['kind' => 'x'])]), 400, 'invalid_plan'];
        yield 'mode' => [self::plan([self::item(['mode' => 'x'])]), 400, 'invalid_plan'];
        yield 'fin avant début' => [self::plan([self::item(['windowEnd' => '2027-01-11T06:19:00Z'])]), 400, 'invalid_plan'];
        yield 'sans média' => [self::plan([self::item(['media' => []])]), 400, 'invalid_plan'];
        yield 'intervention multiple' => [self::plan([self::item(['kind' => 'voice_track'])]), 400, 'invalid_plan'];
        yield 'intervention stricte' => [self::plan([self::item([
            'kind' => 'voice_track', 'mode' => 'strict', 'media' => ['a'],
        ])]), 400, 'invalid_plan'];
        yield 'média' => [self::plan([self::item(['media' => [1]])]), 400, 'invalid_plan'];
    }

    #[DataProvider('invalid')]
    public function testRefus(string $json, int $status, string $code): void
    {
        try {
            PlanDocument::parse($json);
            self::fail('Refus attendu.');
        } catch (PlanException $e) {
            self::assertSame($status, $e->status);
            self::assertSame($code, $e->toArray()['code']);
        }
    }

    public function testLitLeCalageDUnEnchainement(): void
    {
        $chain = ['kind' => 'voice_track', 'media' => ['a', 'v', 'c']];
        $mix = ['voiceLeadMs' => 3000, 'nextLeadMs' => 2000, 'musicDuckDb' => -12];
        $parse = static fn(array $more): ?string => PlanDocument::parse(self::plan([self::item($more)]))->items[self::ID]->mix;

        self::assertSame('3000:2000:-12', $parse($chain + ['mix' => $mix]));
        // Portail d'avant la 0.10.0, ou calage nul : à la suite.
        self::assertNull($parse($chain));
        self::assertNull($parse($chain + ['mix' => null]));
        // Sans enchaînement, un calage n'a pas de sens.
        self::assertNull($parse(['mix' => $mix]));
        self::assertNull($parse(['kind' => 'voice_track', 'media' => ['v'], 'mix' => $mix]));
    }

    #[DataProvider('mauvaisCalages')]
    public function testUnMauvaisCalageEstIgnoreSansRefuserLePlan(mixed $mix): void
    {
        $item = self::item(['kind' => 'voice_track', 'media' => ['a', 'v', 'c'], 'mix' => $mix]);

        self::assertNull(PlanDocument::parse(self::plan([$item]))->items[self::ID]->mix);
    }

    public static function mauvaisCalages(): iterable
    {
        yield 'texte' => ['3000'];
        yield 'champ absent' => [['voiceLeadMs' => 3000, 'nextLeadMs' => 2000]];
        yield 'avance négative' => [['voiceLeadMs' => -1, 'nextLeadMs' => 0, 'musicDuckDb' => -12]];
        yield 'nombre à virgule' => [['voiceLeadMs' => 1.5, 'nextLeadMs' => 0, 'musicDuckDb' => -12]];
        yield 'musique montée' => [['voiceLeadMs' => 0, 'nextLeadMs' => 0, 'musicDuckDb' => 3]];
        yield 'baisse hors borne' => [['voiceLeadMs' => 0, 'nextLeadMs' => 0, 'musicDuckDb' => -25]];
    }

    public function testLeCalageFaitPartieDeLElement(): void
    {
        $item = ['kind' => 'voice_track', 'media' => ['a', 'v', 'c']];
        $mix = ['voiceLeadMs' => 3000, 'nextLeadMs' => 2000, 'musicDuckDb' => -12];
        $with = PlanDocument::parse(self::plan([self::item($item + ['mix' => $mix])]));

        self::assertNotSame($with->hash(), PlanDocument::parse(self::plan([self::item($item)]))->hash());
        self::assertEquals($with->items[self::ID], \Plugin\AzuraPortail\Plan\PlanItem::fromRow($with->items[self::ID]->toRow()));
    }

    public function testUneEmissionGardeSesVoixEtLeurCalage(): void
    {
        $mix = ['voiceLeadMs' => 3000, 'nextLeadMs' => 2000, 'musicDuckDb' => -12];
        $show = ['kind' => 'show', 'media' => ['a', 'v', 'b', 'w', 'c'], 'voices' => [
            ['position' => 3, 'mix' => ['voiceLeadMs' => -1]], // Calage mal formé : à la suite.
            ['position' => 1, 'mix' => $mix],
        ]];
        $item = PlanDocument::parse(self::plan([self::item($show)]))->items[self::ID];

        self::assertSame([1 => '3000:2000:-12', 3 => null], $item->voices);
        self::assertSame([true, false, true, false, true], array_map($item->isChosenSong(...), range(0, 4)));
        self::assertEquals($item, \Plugin\AzuraPortail\Plan\PlanItem::fromRow($item->toRow()));
        self::assertSame([], PlanDocument::parse(self::plan([self::item(['kind' => 'show', 'media' => ['a']])]))->items[self::ID]->voices);
    }

    public function testLesSonsDUneEmissionNeFontJamaisRefuserLePlan(): void
    {
        $show = self::item(['id' => '0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a11', 'kind' => 'show', 'media' => ['absent']]);

        self::assertSame(['a', 'b'], PlanDocument::parse(self::plan([self::item(), $show]))->mediaIds());
    }

    #[DataProvider('mauvaisesEmissions')]
    public function testUneEmissionMalFormeeEstRefusee(array $fields): void
    {
        $this->expectException(PlanException::class);
        PlanDocument::parse(self::plan([self::item(['kind' => 'show', 'media' => ['a', 'v', 'w', 'b']] + $fields)]));
    }

    public static function mauvaisesEmissions(): iterable
    {
        yield 'mode strict' => [['mode' => 'strict']];
        yield 'voix en tête' => [['voices' => [['position' => 0]]]];
        yield 'voix en fin' => [['voices' => [['position' => 3]]]];
        yield 'deux voix de suite' => [['voices' => [['position' => 1], ['position' => 2]]]];
        yield 'même position' => [['voices' => [['position' => 1], ['position' => 1]]]];
        yield 'position en texte' => [['voices' => [['position' => '1']]]];
        yield 'voix qui ne sont pas une liste' => [['voices' => ['position' => 1]]];
    }

    public function testLitLesCoupuresDUneEmissionEnregistree(): void
    {
        $break = '0194F3C2-7B1E-7C4A-9D57-1F0F6F1B2A99';
        $item = PlanDocument::parse(self::plan([self::item(['kind' => 'show', 'media' => ['a', 'b'], 'breaks' => [
            ['after' => -1, 'itemId' => $break, 'notBefore' => '2027-01-11T06:15:00Z'],
            ['after' => 0, 'itemId' => $break, 'notBefore' => '2027-01-11T06:20:00Z'],
        ]])]))->items[self::ID];

        self::assertSame([
            ['after' => -1, 'item' => strtolower($break), 'notBefore' => '2027-01-11 06:15:00'],
            ['after' => 0, 'item' => strtolower($break), 'notBefore' => '2027-01-11 06:20:00'],
        ], $item->breaks);
        self::assertTrue($item->isRecorded());
        self::assertFalse($item->isChosenSong(0)); // Jouée en entier, sans fondu.
        self::assertSame($item->toRow(), \Plugin\AzuraPortail\Plan\PlanItem::fromRow($item->toRow())->toRow());

        $whole = static fn(array $more): bool => PlanDocument::parse(self::plan([self::item($more)]))->items[self::ID]->isRecorded();
        self::assertTrue($whole(['kind' => 'show', 'media' => ['a'], 'breaks' => []]));
        self::assertFalse($whole(['kind' => 'show', 'media' => ['a']]));
        self::assertFalse($whole(['breaks' => []]));
    }

    #[DataProvider('invalidBreaks')]
    public function testRefuseDesCoupuresIncoherentes(array $fields): void
    {
        $this->expectException(PlanException::class);
        PlanDocument::parse(self::plan([self::item(['kind' => 'show', 'media' => ['a', 'b', 'c']] + $fields)]));
    }

    public static function invalidBreaks(): iterable
    {
        $break = static fn(int $after): array => ['after' => $after, 'itemId' => self::ID, 'notBefore' => '2027-01-11T06:20:00Z'];
        yield 'pas une liste' => [['breaks' => ['after' => 0]]];
        yield 'partie inconnue' => [['breaks' => [$break(3)]]];
        yield 'avant le début' => [['breaks' => [$break(-2)]]];
        yield 'dans le désordre' => [['breaks' => [$break(1), $break(0)]]];
        yield 'élément sans identifiant' => [['breaks' => [['itemId' => 'x'] + $break(0)]]];
        yield 'heure sans fuseau' => [['breaks' => [['notBefore' => '2027-01-11T06:20:00'] + $break(0)]]];
        yield 'avec des voix' => [['breaks' => [], 'voices' => [['position' => 1]]]];
    }
}
