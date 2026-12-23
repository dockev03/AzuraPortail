import { describe, expect, it } from 'vitest';
import { bars, duration } from './audio';

describe('sons', () => {
  it('écrit une durée', () => {
    expect(duration(187_400)).toBe('3:07');
    expect(duration(3_723_000)).toBe('1:02:03');
  });

  it('garde la crête de chaque tranche', () => {
    expect(bars(btoa(String.fromCharCode(0, 255, 51, 0)), 2)).toEqual([1, 0.2]);
    expect(bars(btoa(''), 2)).toEqual([]);
  });
});
