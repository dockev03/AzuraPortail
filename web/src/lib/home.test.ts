import { describe, expect, it } from 'vitest';
import type { ScheduleContent, ScheduleException, ScheduleSlot } from '#lib/api.ts';
import type { Period } from '#lib/history.ts';
import {
  againstWeekBefore,
  airingTotal,
  audienceRange,
  programmeOf,
  stationDate,
  sumAirings,
  weekByDay,
  weekShares
} from './home.ts';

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

describe('cartes de l’accueil', () => {
  const paris = 'Europe/Paris';

  it('prend les 14 jours finis à la date de la station', () => {
    expect(audienceRange(new Date('2026-06-10T21:59:00Z'), paris)).toEqual({
      from: '2026-05-27',
      to: '2026-06-09'
    });
    // Une minute plus tard, il est le 11 à la station.
    expect(audienceRange(new Date('2026-06-10T22:00:00Z'), paris)).toEqual({
      from: '2026-05-28',
      to: '2026-06-10'
    });
  });

  it.each([
    // Passage à l'heure d'été (29 mars) puis d'hiver (25 octobre).
    ['2026-03-29T22:00:00Z', '2026-03-16', '2026-03-29'],
    ['2026-03-29T21:59:00Z', '2026-03-15', '2026-03-28'],
    ['2026-10-25T23:00:00Z', '2026-10-12', '2026-10-25'],
    ['2026-10-25T22:59:00Z', '2026-10-11', '2026-10-24']
  ])('ne perd aucun jour au changement d’heure (%s)', (now, from, to) => {
    expect(audienceRange(new Date(now), paris)).toEqual({ from, to });
  });

  const period = (startsOn: string, listeners: number | null): Period => ({
    figures: {
      startsOn,
      endsOn: startsOn,
      cause: listeners === null ? 'unproven' : null,
      coverage: 1,
      airSeconds: null,
      audience: listeners === null ? null : { listeners, connections: listeners, listenSeconds: 0 },
      bots: null
    },
    yearBefore: null,
    delta: null,
    breakdown: null
  });

  it('met chaque jour face au même jour de la semaine précédente, trous compris', () => {
    const dates = Array.from({ length: 14 }, (_, index) =>
      new Date(Date.UTC(2026, 2, 16 + index)).toISOString().slice(0, 10)
    );
    const periods = dates.map((date, index) =>
      period(date, index === 3 || index === 12 ? null : index)
    );
    const week = againstWeekBefore(periods);

    expect(week.map((day) => day.figures.startsOn)).toEqual(dates.slice(7));
    expect(week.map((day) => day.yearBefore?.startsOn)).toEqual(dates.slice(0, 7));
    expect(week[3]!.yearBefore?.audience).toBeNull();
    expect(week[5]!.figures.audience).toBeNull();
  });

  it('additionne les passages sans les compter deux fois', () => {
    const sum = sumAirings([
      { date: '2026-06-08', aired: 2, planned: 0, missed: 1 },
      { date: '2026-06-09', aired: 0, planned: 3, missed: 0 }
    ]);
    expect(sum).toEqual({ aired: 2, planned: 3, missed: 1 });
    expect(airingTotal(sum)).toBe(6);
  });
});
