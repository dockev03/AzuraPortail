<?php

declare(strict_types=1);

namespace Plugin\AzuraPortail\Tests;

use PHPUnit\Framework\Attributes\DataProvider;
use Plugin\AzuraPortail\Plan\PlanStore;
use Plugin\AzuraPortail\Plan\ShowState;

/** Émission de 12:00 à 12:30. */
final class PlanStoreShowTest extends MariaDbCase
{
    private const SHOW = '11111111-1111-1111-1111-111111111111';
    private const BREAK = '22222222-2222-2222-2222-222222222222';

    private function store(): PlanStore
    {
        return new PlanStore($this->db);
    }

    private function state(?string $state, ?string $at): void
    {
        $this->db->update('portail_plan_item', ['show_state' => $state, 'show_state_at' => $at], ['id' => self::SHOW]);
    }

    /** @return iterable<string, array{?string, ?string, string, string, bool}> */
    public static function holds(): iterable
    {
        yield 'avant l\'heure, vue par la file en avance' => [null, null, '12:05:00', '11:55:00', true];
        yield 'à l\'antenne' => ['open', '12:09:00', '12:12:00', '12:10:00', true];
        yield 'heure hors du créneau' => ['open', '12:29:00', '12:30:00', '12:29:30', false];
        yield 'tâche muette' => ['open', '12:01:00', '12:12:00', '12:10:00', false];
        yield 'jamais prise en charge' => [null, null, '12:12:00', '12:10:00', false];
        yield 'arrêtée par un direct' => ['live', '12:09:00', '12:12:00', '12:10:00', false];
        yield 'source absente' => ['unavailable', '12:09:00', '12:12:00', '12:10:00', false];
    }

    #[DataProvider('holds')]
    public function testLAutoDjNeLaisseLesEcransQuALUneEmissionQuiTourne(?string $state, ?string $stateAt, string $at, string $now, bool $isHeld): void
    {
        $this->addItem('show');
        $this->state($state, $stateAt === null ? null : "2026-06-10 $stateAt");

        self::assertSame($isHeld, $this->store()->isHeldByShow(1, "2026-06-10 $at", "2026-06-10 $now"));
    }

    public function testLaFileOrdinaireNePrendJamaisUneEmission(): void
    {
        $this->addItem('show');
        $this->addItem('clock', self::BREAK);

        self::assertSame(['clock'], array_column($this->store()->due(1, '2026-06-10 12:10:00', 'soft'), 'kind'));
        self::assertSame([], $this->store()->due(1, '2026-06-10 12:10:00', 'soft', PlanStore::LANE_SHOW));
    }

    public function testUneEmissionEstSuivieJusquALaFin(): void
    {
        $this->addItem('show');
        $store = $this->store();

        self::assertCount(0, $store->currentShows(1, '2026-06-10 11:56:00'));
        self::assertCount(1, $store->currentShows(1, '2026-06-10 11:57:00'));
        self::assertCount(1, $store->currentShows(1, '2026-06-10 12:45:00'));
        $store->setShowState(1, self::SHOW, ShowState::LIVE);
        self::assertCount(0, $store->currentShows(1, '2026-06-10 12:10:00'));
    }

    /** @return iterable<string, array{string, ?string, string, bool}> */
    public static function broadcasts(): iterable
    {
        yield 'fini avant l\'heure' => ['11:00:00', '11:59:00', '12:10:00', false];
        yield 'encore là avant l\'heure' => ['11:00:00', null, '11:58:00', false];
        yield 'déborde sur l\'émission' => ['11:00:00', '12:01:00', '12:10:00', true];
        yield 'pendant l\'émission' => ['12:05:00', '12:06:00', '12:10:00', true];
    }

    #[DataProvider('broadcasts')]
    public function testUnDirectArreteLEmission(string $start, ?string $end, string $now, bool $isStopped): void
    {
        $this->addItem('show');
        $this->db->insert('station_streamer_broadcasts', [
            'station_id' => 1,
            'timestamp_start' => "2026-06-10 $start",
            'timestamp_end' => $end === null ? null : "2026-06-10 $end",
        ]);
        $item = $this->store()->currentShows(1, '2026-06-10 12:00:00')[0];

        self::assertSame($isStopped, $this->store()->crossedLive(1, $item, "2026-06-10 $now"));
    }

    public function testApresUnRedemarrageSeulCeQuiAEtePasseEstGarde(): void
    {
        $this->addItem('show');
        $this->addItem('ad_break', self::BREAK);
        $this->queue(1, self::SHOW, 0, history: 70, playedAt: '2026-06-10 12:00:02');
        $this->queue(2, self::SHOW, 1);
        $this->queue(3, self::SHOW, 2);
        $this->queue(4, self::BREAK, 0);
        $store = $this->store();

        self::assertSame(3, $store->nextShowPosition(1, self::SHOW, false));
        self::assertSame(1, $store->nextShowPosition(1, self::SHOW, true));
        $store->discardUnplayed(1);

        self::assertSame(1, $store->nextShowPosition(1, self::SHOW, false));
        // L'écran confié à l'émission redevient disponible pour l'AutoDJ.
        self::assertSame(['ad_break'], array_column($store->due(1, '2026-06-10 12:10:00', 'soft'), 'kind'));
    }

    public function testUneHeureStricteEnCoursNEstPasOubliee(): void
    {
        $this->addItem('show');
        $this->addItem('ad_break', self::BREAK, 'strict');
        $this->queue(1, self::BREAK, 0);

        $this->store()->discardUnplayed(1);

        self::assertSame(1, (int)$this->db->fetchOne('SELECT COUNT(*) FROM portail_plan_queue'));
    }

    public function testUnEcranPrevuAUneCoupurePasseMemeEnAvance(): void
    {
        $this->addItem('show');
        $this->addItem('ad_break', self::BREAK);
        $store = $this->store();

        // `addItem` le prévoit à midi : la file ordinaire l'attend, la coupure le prend.
        self::assertSame([], $store->due(1, '2026-06-10 11:58:00', 'soft', PlanStore::LANE_SHOW));
        self::assertCount(1, $store->planned(1, '2026-06-10 11:58:00', [self::BREAK]));
        self::assertSame([], $store->planned(1, '2026-06-10 11:58:00', [self::SHOW]));
        self::assertSame([], $store->planned(1, '2026-06-10 23:00:00', [self::BREAK])); // Périmé.
        self::assertSame([], $store->planned(1, '2026-06-10 11:58:00', []));

        $this->queue(1, self::BREAK, 0);
        self::assertSame([], $store->planned(1, '2026-06-10 11:58:00', [self::BREAK])); // Déjà parti.
    }

    private function queue(int $id, string $item, int $position, ?int $history = null, ?string $playedAt = null): void
    {
        $this->db->insert('station_queue', ['id' => $id, 'sent_to_autodj' => 1, 'is_played' => 1, 'timestamp_played' => $playedAt]);
        $this->db->insert('portail_plan_queue', ['queue_id' => $id, 'station_id' => 1, 'item_id' => $item, 'position' => $position, 'history_id' => $history]);
    }
}
