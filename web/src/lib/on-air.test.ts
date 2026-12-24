import { describe, expect, it } from 'vitest';
import { t } from '#lib/i18n/index.ts';
import { ageNow, ageText, isStale, stationTime } from './on-air.ts';

describe('fraîcheur des données', () => {
  it('l’âge continue de courir quand le portail ne répond plus', () => {
    expect(ageNow(10, 1000, 1000)).toBe(10);
    expect(ageNow(10, 1000, 61_000)).toBe(70);
    expect(ageNow(null, 1000, 61_000)).toBeNull();
  });

  it('ancienne au-delà de 60 s, ou jamais reçue', () => {
    expect(isStale(60)).toBe(false);
    expect(isStale(61)).toBe(true);
    expect(isStale(null)).toBe(true);
  });

  it('s’écrit en secondes, minutes puis heures', () => {
    expect(ageText(75, t)).toBe('il y a 75 s');
    expect(ageText(180, t)).toBe('il y a 3 min');
    expect(ageText(7200, t)).toBe('il y a 2 h');
    expect(ageText(null, t)).toBe('jamais');
  });

  it('garde l’heure de la station', () => {
    expect(stationTime('2026-06-10T14:05:00+02:00')).toBe('14:05');
  });
});
