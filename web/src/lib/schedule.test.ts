import { describe, expect, it } from 'vitest';
import type { ScheduleIssue, ScheduleSlot } from '#lib/api.ts';
import {
  conflictKeys,
  copyDay,
  describeException,
  describeIssue,
  durationBetween,
  endOf,
  isBlocking,
  isOnStep,
  moved,
  piecesOf,
  resized,
  snap,
  weekdayOf
} from './schedule.ts';

const slot = (values: Partial<ScheduleSlot> = {}): ScheduleSlot => ({
  key: 'a',
  day: 'monday',
  time: '08:00:00',
  durationMinutes: 60,
  kind: 'live',
  showId: 's',
  ...values
});

const issue = (values: Partial<ScheduleIssue>): ScheduleIssue => ({
  type: 'gap',
  day: 'monday',
  date: null,
  time: '10:00:00',
  durationMinutes: 90,
  keys: [],
  ...values
});

describe('grille', () => {
  it('une fin avant le début tombe le lendemain', () => {
    expect(durationBetween('08:00', '09:30')).toBe(90);
    expect(durationBetween('23:00', '01:00')).toBe(120);
    expect(durationBetween('00:00', '00:00')).toBe(1440);
    expect(endOf(slot({ time: '23:00:00', durationMinutes: 120 }))).toBe('01:00');
  });

  it('un créneau qui passe minuit occupe deux colonnes, dimanche soir compris', () => {
    const late = slot({ day: 'sunday', time: '23:00:00', durationMinutes: 120 });
    expect(piecesOf([late], 'sunday')).toMatchObject([
      { start: 1380, end: 1440, continued: false }
    ]);
    expect(piecesOf([late], 'monday')).toMatchObject([{ start: 0, end: 60, continued: true }]);
    expect(piecesOf([late], 'tuesday')).toEqual([]);
  });

  it('un déplacement peut changer de jour et boucler sur la semaine', () => {
    expect(moved(slot(), 1, 30)).toMatchObject({ day: 'tuesday', time: '08:30' });
    expect(moved(slot({ time: '00:00:00' }), 0, -15)).toMatchObject({
      day: 'sunday',
      time: '23:45'
    });
    expect(moved(slot({ day: 'sunday' }), 1, 0)).toMatchObject({ day: 'monday', time: '08:00' });
  });

  it('la durée reste entre 5 minutes et 24 heures', () => {
    expect(resized(slot(), -500).durationMinutes).toBe(5);
    expect(resized(slot(), 5000).durationMinutes).toBe(1440);
    expect(snap(22)).toBe(15);
    expect(snap(23)).toBe(30);
  });

  it('la copie d’un jour remplace les jours visés avec de nouvelles clés', () => {
    let next = 0;
    const result = copyDay(
      [slot(), slot({ key: 'old', day: 'friday' }), slot({ key: 'kept', day: 'sunday' })],
      'monday',
      ['monday', 'friday'],
      () => `new${next++}`
    );
    expect(result.map((s) => [s.key, s.day])).toEqual([
      ['a', 'monday'],
      ['kept', 'sunday'],
      ['new0', 'friday']
    ]);
  });

  it('une heure hors du pas de 5 minutes est repérée', () => {
    expect(isOnStep('08:05')).toBe(true);
    expect(isOnStep('08:07')).toBe(false);
    expect(isOnStep('')).toBe(false);
  });

  it('le jour d’une date ne dépend pas du navigateur', () => {
    expect(weekdayOf('2026-06-12')).toBe('friday');
    expect(weekdayOf('2026-06-14')).toBe('sunday');
  });

  it('un trou se confirme, un chevauchement bloque', () => {
    expect(isBlocking(issue({}))).toBe(false);
    expect(isBlocking(issue({ type: 'skipped' }))).toBe(false);
    expect(isBlocking(issue({ type: 'overlap' }))).toBe(true);
    expect([...conflictKeys([issue({ type: 'overlap', keys: ['a', 'b'] }), issue({})])]).toEqual([
      'a',
      'b'
    ]);
  });

  it('dit en clair ce qui ne va pas', () => {
    const content = {
      slots: [slot(), slot({ key: 'b', kind: 'music', showId: null })],
      exceptions: []
    };
    expect(describeIssue(issue({}), content, {})).toBe(
      'Trou lundi à 10:00 (1 h 30 min) : la musique H24 prend le relais'
    );
    expect(
      describeIssue(issue({ type: 'overlap', keys: ['a', 'b'] }), content, { s: 'Matinale' })
    ).toBe('Chevauchement lundi à 10:00 : Matinale, Musique (1 h 30 min)');
  });

  it('décrit une exception, même si son créneau a disparu', () => {
    const cancel = {
      key: 'e',
      date: '2026-06-15',
      action: 'cancel' as const,
      slotKey: 'a',
      time: null,
      durationMinutes: null,
      kind: null,
      showId: null
    };
    expect(describeException(cancel, [slot()], { s: 'Matinale' })).toBe(
      'Annulé : 08:00-09:00 Matinale'
    );
    expect(describeException(cancel, [], {})).toBe('Annulé : Créneau absent');
  });
});
