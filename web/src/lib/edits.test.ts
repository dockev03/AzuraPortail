import { describe, expect, it } from 'vitest';
import {
  change,
  fadeAt,
  keptMs,
  parseTime,
  playableAt,
  preciseTime,
  problemOf,
  redo,
  scroll,
  startHistory,
  tidy,
  undo,
  visiblePeaks,
  wholeSound,
  zoom
} from './edits.ts';

const length = 10_000;
const whole = wholeSound(length);
const cut = (startMs: number, endMs: number) => ({ startMs, endMs });

describe('points', () => {
  it('range, fusionne et borne les coupes', () => {
    const edit = tidy(
      { ...whole, cuts: [cut(6000, 5000), cut(2000, 3000), cut(2500, 3500), cut(3505, 4000)] },
      length
    );
    expect(edit.cuts).toEqual([cut(2000, 4000), cut(5000, 6000)]);
    expect(keptMs(edit)).toBe(7000);
  });

  it('change une coupe de bord en début ou en fin', () => {
    const edit = tidy({ ...whole, cuts: [cut(0, 1500), cut(9000, 12_000)] }, length);
    expect(edit).toEqual({ ...whole, startMs: 1500, endMs: 9000 });
  });

  it('oublie une coupe sortie des bornes', () => {
    expect(tidy({ ...whole, startMs: 4000, cuts: [cut(1000, 2000)] }, length).cuts).toEqual([]);
  });

  it('dit ce qui empêche d’envoyer', () => {
    expect(problemOf(whole)).toBeUndefined();
    expect(problemOf({ ...whole, endMs: 900 })).toBe('too_short');
    expect(problemOf({ ...whole, fadeInMs: 6000, fadeOutMs: 6000 })).toBe('fades');
    const cuts = Array.from({ length: 51 }, (_, i) => cut(100 + i * 100, 150 + i * 100));
    expect(problemOf({ ...whole, cuts })).toBe('too_many');
  });

  it('tout couper laisse un son vide, refusé', () => {
    expect(problemOf(tidy({ ...whole, cuts: [cut(0, length)] }, length))).toBe('too_short');
  });
});

describe('écoute', () => {
  const edit = { ...whole, startMs: 1000, endMs: 9000, cuts: [cut(3000, 5000)] };

  it('saute les coupes et s’arrête à la fin', () => {
    expect(playableAt(edit, 0)).toBe(1000);
    expect(playableAt(edit, 2999)).toBe(2999);
    expect(playableAt(edit, 3000)).toBe(5000);
    expect(playableAt(edit, 5000)).toBe(5000);
    expect(playableAt(edit, 9000)).toBeUndefined();
  });

  it('place les fondus sur le son gardé', () => {
    const faded = { ...edit, fadeInMs: 4000, fadeOutMs: 1000 };
    expect(fadeAt(faded, 1000)).toBe(0);
    expect(fadeAt(faded, 3000)).toBe(0.5);
    // La coupe ne compte pas dans le fondu.
    expect(fadeAt(faded, 5000)).toBe(0.5);
    expect(fadeAt(faded, 7000)).toBe(1);
    expect(fadeAt(faded, 8500)).toBe(0.5);
    expect(fadeAt(edit, 1000)).toBe(1);
  });
});

describe('historique', () => {
  it('annule, rétablit, et oublie l’avenir après un changement', () => {
    const a = { ...whole, startMs: 100 };
    const b = { ...whole, startMs: 200 };
    let history = change(change(startHistory(whole), a), b);
    history = undo(undo(history));
    expect(history.now).toEqual(whole);
    expect(undo(history)).toEqual(history);
    history = redo(history);
    expect(history.now).toEqual(a);
    history = change(history, whole);
    expect(redo(history)).toEqual(history);
    expect(undo(history).now).toEqual(a);
  });

  it('ignore un changement sans effet', () => {
    const history = startHistory(whole);
    expect(change(history, { ...whole })).toBe(history);
  });
});

describe('vue', () => {
  it('zoome autour d’un point sans sortir du son', () => {
    const all = { fromMs: 0, spanMs: length };
    expect(zoom(all, 2, 5000, length)).toEqual({ fromMs: 2500, spanMs: 5000 });
    expect(zoom(all, 100, 10_000, length)).toEqual({ fromMs: 8000, spanMs: 2000 });
    expect(zoom({ fromMs: 8000, spanMs: 2000 }, 0.01, 9000, length)).toEqual(all);
    expect(scroll({ fromMs: 9500, spanMs: 2000 }, length).fromMs).toBe(8000);
    // Plus court que le zoom maximal.
    expect(zoom({ fromMs: 0, spanMs: 1500 }, 4, 700, 1500)).toEqual({ fromMs: 0, spanMs: 1500 });
  });

  it('garde la plus forte crête de chaque barre', () => {
    const peaks = new Uint8Array([0, 255, 0, 0, 51, 0, 0, 0]);
    expect(visiblePeaks(peaks, 20, { fromMs: 0, spanMs: 160 }, 2)).toEqual([1, 0.2]);
    expect(visiblePeaks(peaks, 20, { fromMs: 80, spanMs: 40 }, 4)).toEqual([0.2, 0.2, 0, 0]);
  });
});

describe('durées', () => {
  it('s’écrivent et se relisent', () => {
    expect(preciseTime(187_250)).toBe('3:07,25');
    expect(preciseTime(3_723_000)).toBe('1:02:03,00');
    expect(preciseTime(59_999)).toBe('1:00,00');
    for (const ms of [0, 187_250, 3_723_010]) expect(parseTime(preciseTime(ms))).toBe(ms);
    expect(parseTime('12')).toBe(12_000);
    expect(parseTime('1:02.5')).toBe(62_500);
    for (const wrong of ['', 'abc', '1:', '-3', '1:2:3:4'])
      expect(parseTime(wrong)).toBeUndefined();
  });
});
