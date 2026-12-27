import { describe, expect, it } from 'vitest';
import type { ScheduleContent, ScheduleException, ScheduleSlot } from '#lib/api.ts';
import { programmeOf, stationDate, weekByDay, weekShares } from './home.ts';

const slot = (key: string, day: ScheduleSlot['day'], time: string, durationMinutes = 60) =>
  ({ key, day, time, durationMinutes, kind: 'live', showId: null }) satisfies ScheduleSlot;

const content = (slots: ScheduleSlot[], exceptions: ScheduleException[] = []): ScheduleContent => ({
  slots,
  exceptions
});

const exception = (
  action: ScheduleException['action'],
  slotKey: string | null,
  time: string | null = null
): ScheduleException => ({
  key: `x-${action}`,
  date: '2026-06-12',
  action,
  slotKey,
  time,
  durationMinutes: time ? 30 : null,
  kind: time ? 'recorded' : null,
  showId: null
});

const keys = (value: ScheduleContent, date: string) =>
  programmeOf(value, date).map((piece) => piece.slot.key);

describe('programme du jour', () => {
  // Le 12/06/2026 est un vendredi.
  const week = [slot('a', 'friday', '07:00'), slot('b', 'friday', '12:00')];

  it('applique annulation, remplacement et ajout à la seule date visée', () => {
    const changed = content(week, [
      exception('cancel', 'a'),
      exception('replace', 'b', '12:30'),
      exception('add', null, '18:00')
    ]);

    expect(keys(changed, '2026-06-12')).toEqual(['x-replace', 'x-add']);
    expect(keys(changed, '2026-06-19')).toEqual(['a', 'b']);
  });

  it('garde la fin d’un créneau commencé la veille', () => {
    const night = content([slot('n', 'thursday', '23:00', 120)]);

    expect(programmeOf(night, '2026-06-12')).toMatchObject([
      { start: 0, end: 60, continued: true }
    ]);
  });

  it('la date est celle de la station, changement d’heure compris', () => {
    expect(stationDate(new Date('2026-03-28T23:30:00Z'), 'Europe/Paris')).toBe('2026-03-29');
    expect(stationDate(new Date('2026-10-24T22:30:00Z'), 'Europe/Paris')).toBe('2026-10-25');
    expect(stationDate(new Date('2026-06-12T23:30:00Z'), 'America/Guadeloupe')).toBe('2026-06-12');
  });
});

describe('semaine type', () => {
  const night = content([slot('n', 'sunday', '23:00', 120)]);

  it('partage un créneau de nuit entre ses deux jours', () => {
    const days = weekByDay(night);

    expect(days[0].minutes.live).toBe(60);
    expect(days[6].minutes.live).toBe(60);
  });

  it('les parts couvrent toute la semaine, libre comprise', () => {
    const shares = weekShares(night);

    expect(shares.map((share) => share.minutes)).toEqual([120, 0, 0, 7 * 1440 - 120]);
    expect(shares.reduce((sum, share) => sum + share.percent, 0)).toBeCloseTo(100);
  });
});
