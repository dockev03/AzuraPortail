import { describe, expect, it } from 'vitest';
import type { MontageComment, SoundVersion } from '#lib/api.ts';
import { commentable, markers, rankOf, sortComments } from './montage.ts';

const version = (id: string, durationMs = 10_000) => ({ id, durationMs }) as SoundVersion;

const comment = (id: string, versionId: string, positionMs: number | null) =>
  ({ id, versionId, positionMs }) as MontageComment;

describe('montage', () => {
  const task = { source: version('brut'), delivered: [version('r1'), version('r2')] };

  it('numérote le brut puis les rendus', () => {
    expect(commentable(task).map((v) => v.id)).toEqual(['brut', 'r1', 'r2']);
    expect(rankOf(task, 'r2')).toBe(2);
    expect(rankOf(task, 'autre')).toBe(-1);
    expect(commentable({ source: null, delivered: [] })).toEqual([]);
  });

  it('range les remarques de la version écoutée dans l’ordre du son', () => {
    const all = [comment('a', 'r1', 4000), comment('b', 'brut', 1000), comment('c', 'r1', null)];
    const sorted = sortComments(all, 'r1');
    expect(sorted.here.map((c) => c.id)).toEqual(['c', 'a']);
    expect(sorted.elsewhere.map((c) => c.id)).toEqual(['b']);
  });

  it('ne place sur la forme d’onde que les remarques de sa version, sans recalage', () => {
    const all = [comment('a', 'r1', 2500), comment('b', 'brut', 1000), comment('c', 'r1', null)];
    expect(markers(all, version('r1'))).toEqual([25]);
  });
});
