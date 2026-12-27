import { describe, expect, it } from 'vitest';
import type { CueSheet } from './cues.ts';
import {
  coversSinging,
  duckAt,
  listeningOf,
  mixOf,
  songPart,
  voicePart,
  type Chain
} from './voice-mix.ts';

/** Titres de 100 s : chant fini à 92 s, intro finie à 5 s. */
const chain = (
  voiceMs = 10_000,
  outro: number | null = 92_000,
  intro: number | null = 5000
): Chain => ({
  previous: { startMs: 0, endMs: 100_000, gainDb: 0, outroStartMs: outro, introEndMs: null },
  voice: { startMs: 0, endMs: voiceMs, gainDb: 0 },
  next: { startMs: 0, endMs: 100_000, gainDb: 0, outroStartMs: null, introEndMs: intro }
});
const at = (c: Chain, lead: number | null = null) => {
  const { clips } = listeningOf(c, mixOf(c, lead, -12));
  return clips.map((clip) => [clip.atMs, clip.fromMs, clip.toMs]);
};

describe('calage de la voix', () => {
  it('la voix part à la fin du chant, l’intro finit avec elle', () => {
    const long = chain(20_000);
    expect(mixOf(long, null, -12)).toEqual({
      voiceLeadMs: 8000,
      nextLeadMs: 5000,
      musicDuckDb: -12
    });
    // Écoute dès 82 s : voix à 92 s, fin à 112 s, titre suivant à 107 s.
    expect(at(long)).toEqual([
      [0, 82_000, 100_000],
      [10_000, 0, 20_000],
      [25_000, 0, 15_000]
    ]);
  });

  it('le titre suivant ne commence jamais avant la sortie du précédent', () => {
    // Voix de 10 s partie à 92 s : elle finit à 102 s, l'intro de 5 s n'a que 2 s de place.
    expect(mixOf(chain(), null, -12).nextLeadMs).toBe(2000);
    expect(at(chain())[2]![0]).toBe(18_000);
  });

  it('une voix courte peut finir avant la sortie du titre', () => {
    expect(mixOf(chain(3000), null, -12).nextLeadMs).toBe(0);
    expect(at(chain(3000))[2]![0]).toBe(18_000);
  });

  it('sans repère, aucune superposition', () => {
    const bare = chain(10_000, null, null);
    const mix = mixOf(bare, null, -12);
    expect(mix).toEqual({ voiceLeadMs: 0, nextLeadMs: 0, musicDuckDb: -12 });
    expect(listeningOf(bare, mix).clips).toEqual(listeningOf(bare, null).clips);
  });

  it('une avance choisie reste dans le titre, et prévient sur du chant', () => {
    expect(mixOf(chain(), 500_000, -12).voiceLeadMs).toBe(100_000);
    expect(mixOf(chain(), -5, -12).voiceLeadMs).toBe(0);
    expect(coversSinging(chain(), mixOf(chain(), 8001, -12))).toBe(true);
    expect(coversSinging(chain(), mixOf(chain(), null, -12))).toBe(false);
  });

  it('la musique baisse avant la voix et remonte après', () => {
    const range = { voiceStartMs: 10_000, voiceEndMs: 20_000, duckDb: -12 };
    expect(
      [9000, 9500, 9750, 10_000, 15_000, 20_000, 20_250, 20_500].map((ms) => duckAt(range, ms))
    ).toEqual([0, 0, -6, -12, -12, -12, -6, 0].map((db) => (db === 0 ? expect.closeTo(0) : db)));
  });
});

describe('lecture d’un titre', () => {
  const sheet = (
    change: Partial<CueSheet['points']> = {},
    rest: Partial<CueSheet> = {}
  ): CueSheet => ({
    points: {
      cueInMs: null,
      cueOutMs: null,
      fadeInMs: null,
      fadeOutMs: null,
      startNextMs: null,
      introEndMs: null,
      outroStartMs: null,
      ...change
    },
    lengthMs: 100_000,
    amplifyDb: null,
    gainDb: 4,
    autoCue: true,
    queued: false,
    sound: 'ready',
    error: null,
    ...rest
  });

  it('suit l’entrée et la sortie, sauf en désordre', () => {
    expect(songPart(sheet({ cueInMs: 2000, cueOutMs: 90_000 }))).toMatchObject({
      startMs: 2000,
      endMs: 90_000
    });
    expect(songPart(sheet({ cueInMs: 90_000, cueOutMs: 2000 }))).toMatchObject({
      startMs: 0,
      endMs: 100_000
    });
  });

  it('prend le volume de l’antenne', () => {
    expect(songPart(sheet()).gainDb).toBe(4);
    expect(songPart(sheet({ introEndMs: 5000 })).gainDb).toBe(4); // Propre au portail : AutoCue reste actif.
    expect(songPart(sheet({ cueInMs: 1000 })).gainDb).toBe(0);
    expect(songPart(sheet({}, { amplifyDb: -3 })).gainDb).toBe(-3);
    expect(songPart(sheet({}, { autoCue: null })).gainDb).toBe(0);
    expect([true, false].map((on) => voicePart({ durationMs: 1000 }, on).gainDb)).toEqual([2, 0]);
  });
});
