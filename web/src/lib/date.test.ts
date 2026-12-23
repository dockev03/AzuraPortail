import { describe, expect, it } from 'vitest';
import { stationTime } from './date';

describe('stationTime', () => {
  it('garde l’heure de la station, quel que soit le navigateur', () => {
    expect(stationTime('2026-10-25T02:30:00+02:00')).toBe('25/10/2026 02:30');
    expect(stationTime('2026-10-25T02:30:00+01:00')).toBe('25/10/2026 02:30');
  });

  it('rend la valeur telle quelle si elle n’est pas une date', () => {
    expect(stationTime('inconnue')).toBe('inconnue');
  });
});
