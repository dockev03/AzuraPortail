import { describe, expect, it } from 'vitest';
import { stationClock } from './clock.ts';

const at = (iso: string) => stationClock(new Date(iso), 'Europe/Paris', 'Europe/Paris');

describe('heure de la station', () => {
  it('saute de 2 h à 3 h au passage à l’heure d’été', () => {
    expect(at('2026-03-29T00:59:00Z').time).toBe('01:59');
    expect(at('2026-03-29T01:00:00Z').time).toBe('03:00');
  });

  it('repasse par 2 h au retour à l’heure d’hiver', () => {
    expect(at('2026-10-25T00:30:00Z').time).toBe('02:30');
    expect(at('2026-10-25T01:30:00Z').time).toBe('02:30');
  });

  it('suit le fuseau de la station et signale un navigateur ailleurs', () => {
    const now = new Date('2026-12-23T23:30:00Z');
    const clock = stationClock(now, 'Europe/Paris', 'America/Montreal');

    expect(clock.time).toBe('00:30');
    expect(clock.date).toContain('24 décembre');
    expect(clock.elsewhere).toBe(true);
    expect(stationClock(now, 'Europe/Paris', 'Europe/Brussels').elsewhere).toBe(false);
  });
});
