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
}
