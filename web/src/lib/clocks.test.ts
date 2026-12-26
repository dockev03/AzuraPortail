import { describe, expect, it } from 'vitest';
import { explain, moveSlot, needsAttention, type Pick } from '#lib/clocks.ts';

const pick: Pick = {
  id: '1',
  position: 0,
  categoryId: 'c',
  category: 'Gold',
  trackId: 't',
  title: 'Titre',
  artist: 'Artiste',
  at: '2026-06-10T14:00:00+02:00',
  reserve: false,
  relaxed: 'none',
  gap: null,
  lastPlayedAt: null,
  candidates: 12,
  eligible: 7,
  pinned: false,
  pinLost: false,
  status: 'synced'
};

describe('horloges (MUS-04)', () => {
  it('explique un choix, une règle levée et un vide', () => {
    expect(explain(pick, String)).toContain('7');
    expect(explain(pick, String)).toContain('12');
    expect(explain({ ...pick, lastPlayedAt: 'hier' }, (iso) => `<${iso}>`)).toContain('<hier>');
    expect(explain({ ...pick, relaxed: 'artist' }, String)).toContain('artiste');
    expect(explain({ ...pick, gap: 'no_track' }, String)).not.toContain('12');
  });

  it('signale ce qui demande un coup d’œil', () => {
    expect(needsAttention(pick)).toBe(false);
    expect(needsAttention({ ...pick, relaxed: 'title' })).toBe(true);
    expect(needsAttention({ ...pick, gap: 'forbidden' })).toBe(true);
    expect(needsAttention({ ...pick, pinLost: true })).toBe(true);
  });

  it('déplace un emplacement sans sortir de la liste', () => {
    expect(moveSlot(['a', 'b', 'c'], 1, -1)).toEqual(['b', 'a', 'c']);
    expect(moveSlot(['a', 'b'], 1, 1)).toEqual(['a', 'b']);
  });
});
