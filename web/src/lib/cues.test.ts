import { describe, expect, it } from 'vitest';
import {
  airedMs,
  gainNotice,
  markerMs,
  place,
  problemOf,
  stateOf,
  type CuePoints,
  type CueSheet
} from './cues';

const none: CuePoints = {
  cueInMs: null,
  cueOutMs: null,
  fadeInMs: null,
  fadeOutMs: null,
  startNextMs: null,
  introEndMs: null,
  outroStartMs: null
};
const length = 30_000;
const sheet = (changed: Partial<CueSheet> = {}): CueSheet => ({
  points: none,
  lengthMs: length,
  amplifyDb: null,
  gainDb: null,
  autoCue: false,
  queued: false,
  sound: 'ready',
  error: null,
  ...changed
});

describe('points de repère', () => {
  it('va de l’entrée au départ du titre suivant', () => {
    expect(airedMs(none, length)).toBe(30_000);
    const points = { ...none, cueInMs: 5000, cueOutMs: 25_000, startNextMs: 20_000 };
    expect(airedMs(points, length)).toBe(15_000);
    expect(airedMs({ ...points, startNextMs: null, fadeOutMs: 4000 }, length)).toBe(16_000);
  });

  it('montre un fondu là où il finit ou commence, et le suit', () => {
    const points = { ...none, cueInMs: 2000, fadeInMs: 1500, cueOutMs: 28_000, fadeOutMs: 3000 };
    expect(markerMs(points, 'fadeInMs', length)).toBe(3500);
    expect(markerMs(points, 'fadeOutMs', length)).toBe(25_000);
    expect(place(points, 'fadeInMs', 4000, length).fadeInMs).toBe(2000);
    expect(place(points, 'fadeOutMs', 29_000, length).fadeOutMs).toBe(0);
    expect(markerMs(none, 'cueInMs', length)).toBeNull();
  });

  it('garde un point dans le titre', () => {
    expect(place(none, 'cueOutMs', 99_000, length).cueOutMs).toBe(length);
    expect(place(none, 'cueInMs', -5, length).cueInMs).toBe(0);
  });

  it.each([
    [{}, undefined],
    [{ cueInMs: 10_000, cueOutMs: 10_000 }, 'bounds'],
    [{ cueOutMs: 0 }, 'bounds'],
    [{ fadeInMs: 20_000, fadeOutMs: 20_000 }, 'fades'],
    [{ cueInMs: 5000, startNextMs: 4000 }, 'outside'],
    [{ introEndMs: 20_000, outroStartMs: 10_000 }, 'intro'],
    [{ startNextMs: 500 }, 'too_short']
  ])('refuse ce qui ne passerait pas : %o', (changed, problem) => {
    expect(problemOf({ ...none, ...changed }, length)).toBe(problem);
  });

  it('dit si chaque point est appliqué', () => {
    const points = { ...none, cueInMs: 1000, startNextMs: 20_000, introEndMs: 8000 };
    const saved = sheet({ points });
    expect(stateOf(saved, points, 'cueInMs')).toBe('applied');
    expect(stateOf(saved, points, 'startNextMs')).toBe('limited');
    expect(stateOf(saved, points, 'introEndMs')).toBe('portal');
    expect(stateOf(saved, points, 'cueOutMs')).toBe('unset');
    expect(stateOf(saved, { ...points, cueInMs: 2000 }, 'cueInMs')).toBe('unsaved');
    expect(stateOf({ ...saved, queued: true }, points, 'cueInMs')).toBe('next_play');
    expect(stateOf({ ...saved, error: 'x' }, points, 'cueInMs')).toBe('unknown');
    expect(stateOf(sheet({ autoCue: true }), none, 'cueInMs')).toBe('autocue');
    expect(stateOf(sheet({ autoCue: true }), none, 'introEndMs')).toBe('unset');
  });

  it('annonce le gain avant d’enregistrer', () => {
    const points = { ...none, cueInMs: 1000 };
    expect(gainNotice(sheet(), points)).toBeUndefined();
    expect(gainNotice(sheet({ autoCue: true }), { ...none, introEndMs: 1 })).toBeUndefined();
    expect(gainNotice(sheet({ autoCue: null }), points)).toBe('unknown');
    expect(gainNotice(sheet({ autoCue: true, amplifyDb: -3, gainDb: 2 }), points)).toBe('kept');
    expect(gainNotice(sheet({ autoCue: true, gainDb: 2 }), points)).toBe('added');
    expect(gainNotice(sheet({ autoCue: true, sound: 'preparing' }), points)).toBe('measuring');
    expect(gainNotice(sheet({ autoCue: true, sound: 'unreadable' }), points)).toBe('unmeasured');
  });
});
