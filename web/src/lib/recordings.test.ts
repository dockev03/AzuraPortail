import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  addParts,
  formatTime,
  moved,
  parseTime,
  screenPlace,
  type RecordedScreen
} from '#lib/recordings.ts';

describe('heures des titres', () => {
  it.each([
    ['0:05', 5_000],
    ['2:03', 123_000],
    ['75:00', 4_500_000],
    ['1:02:03', 3_723_000]
  ])('lit %s', (text, expected) => {
    expect(parseTime(text)).toBe(expected);
  });

  it.each(['', '12', '1:60', '1:2', '1:75:00', 'a:00'])('refuse « %s »', (text) => {
    expect(parseTime(text)).toBeNull();
  });

  it('écrit ce qu’il relit', () => {
    for (const ms of [0, 59_000, 600_000, 3_723_000]) expect(parseTime(formatTime(ms))).toBe(ms);
  });
});

describe('ordre des parties', () => {
  it('monte et descend d’un rang, sans sortir de la liste', () => {
    expect(moved(['a', 'b', 'c'], 'b', -1)).toEqual(['b', 'a', 'c']);
    expect(moved(['a', 'b', 'c'], 'b', 1)).toEqual(['a', 'c', 'b']);
    expect(moved(['a', 'b'], 'a', -1)).toEqual(['a', 'b']);
  });
});

describe('dépôt de plusieurs parties', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('crée une partie par fichier et envoie chacun dessus', async () => {
    let parts = 0;
    const bodies: unknown[] = [];
    vi.stubGlobal('fetch', async (url: string, init: RequestInit) => {
      if (url.endsWith('/parts')) return Response.json({ id: `p${++parts}` }, { status: 201 });
      if (url === '/api/uploads') {
        const body = JSON.parse(init.body as string);
        bodies.push(body.recordingPartId);
        return Response.json({ id: 'u', size: body.size, received: body.size, chunkSize: 10 });
      }
      return Response.json({ id: 's' }, { status: 201 });
    });

    await addParts('r', [new File(['a'], '1.mp3'), new File(['b'], '2.mp3')], () => {});

    expect(bodies).toEqual(['p1', 'p2']);
  });
});

describe('place d’un écran', () => {
  const screen: RecordedScreen = {
    planItemId: 'a',
    at: '2026-06-17T07:20:00+02:00',
    durationMs: 30_000,
    kind: 'ad_break',
    expectedAt: '2026-06-17T07:15:30+02:00',
    after: 0,
    unplaced: false,
    airStatus: null
  };

  it.each([
    [{}, 'Après la partie 1, vers 07:15'],
    [{ after: -1 }, 'Juste avant la partie 1, vers 07:15'],
    [
      { expectedAt: null, after: null, unplaced: true },
      'Aucune coupure assez proche : ne passera pas'
    ],
    [{ expectedAt: null, after: null }, 'Hors de l’émission, à son heure']
  ])('%o', (change, expected) => {
    expect(screenPlace({ ...screen, ...change })).toBe(expected);
  });
});
