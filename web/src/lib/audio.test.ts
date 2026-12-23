import { describe, expect, it } from 'vitest';
import { bars, decimal, duration } from './audio';

describe('sons', () => {
  it('écrit une durée', () => {
    expect(duration(187_400)).toBe('3:07');
    expect(duration(3_723_000)).toBe('1:02:03');
  });

  it('écrit un volume', () => {
    expect(decimal(-16.24)).toBe('-16,2');
    expect(decimal(null)).toBe('-');
  });

  it('garde la crête de chaque tranche', () => {
    expect(bars(btoa(String.fromCharCode(0, 255, 51, 0)), 2)).toEqual([1, 0.2]);
    expect(bars(btoa(''), 2)).toEqual([]);
  });
});
