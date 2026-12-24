import { describe, expect, it } from 'vitest';
import { afterFor, clockOf, formatDuration, parseDuration } from './rundown.ts';

describe('conducteur', () => {
  it('lit les durées en secondes, minutes ou heures', () => {
    expect(['90', '1:30', '1:02:03', ''].map(parseDuration)).toEqual([90, 90, 3723, 0]);
    expect(['1:75', 'abc', '1:', '-3'].map(parseDuration)).toEqual([null, null, null, null]);
  });

  it('écrit les durées sans signe', () => {
    expect([5, 90, -90, 3723].map(formatDuration)).toEqual(['0:05', '1:30', '1:30', '1:02:03']);
  });

  it('garde l’heure de la station', () => {
    expect(clockOf('2026-06-10T07:00:05+02:00')).toBe('07:00:05');
  });

  it('désigne la ligne précédente après un déplacement', () => {
    const lines = [{ id: 'a' }, { id: 'b' }, { id: 'c' }];
    expect(afterFor(lines, 'a', 2)).toBe('c');
    expect(afterFor(lines, 'c', 0)).toBeNull();
    expect(afterFor(lines, 'c', 1)).toBe('a');
    expect(afterFor(lines, 'b', 1)).toBe(false);
    expect(afterFor(lines, 'b', 3)).toBe(false);
  });
});
