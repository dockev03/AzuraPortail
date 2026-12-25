import { describe, expect, it } from 'vitest';
import type { ArchiveDay } from '#lib/api.ts';
import {
  audioUrl,
  checkExtract,
  clockAt,
  dateIn,
  hoursOf,
  instantOf,
  isRepeated,
  placeIn,
  playable,
  shiftDate
} from './archive.ts';

const day = (part: Partial<ArchiveDay> = {}): ArchiveDay => ({
  date: '2026-06-10',
  today: '2026-06-10',
  end: '2026-06-11T00:00:00+02:00',
  retentionDays: 90,
  hours: Array.from(
    { length: 24 },
    (_, i) => `2026-06-10T${String(i).padStart(2, '0')}:00:00+02:00`
  ),
  files: [],
  gaps: [],
  windows: [{ start: '2026-06-10T00:00:00+02:00', end: '2026-06-11T00:00:00+02:00' }],
  blocks: [],
  plays: [],
  markers: [],
  ...part
});

/** Dimanche 25 octobre 2026 à Paris : 2 h passe deux fois. */
const autumn = day({
  date: '2026-10-25',
  end: '2026-10-26T00:00:00+01:00',
  hours: [
    '2026-10-25T00:00:00+02:00',
    '2026-10-25T01:00:00+02:00',
    '2026-10-25T02:00:00+02:00',
    '2026-10-25T02:00:00+01:00',
    ...Array.from(
      { length: 21 },
      (_, i) => `2026-10-25T${String(i + 3).padStart(2, '0')}:00:00+01:00`
    )
  ]
});

describe('heures de l’archive', () => {
  it('la date est celle de la station, pas celle du navigateur', () => {
    expect(dateIn(new Date('2026-06-10T22:30:00Z'), 'Europe/Paris')).toBe('2026-06-11');
    expect(shiftDate('2026-03-01', -1)).toBe('2026-02-28');
  });

  it('distingue les deux passages de 2 h', () => {
    expect(hoursOf(autumn)).toHaveLength(25);
    expect([2, 3].map((i) => isRepeated(autumn, i))).toEqual([false, true]);
    expect(instantOf(autumn, 2, '02:30:00')).toBe(Date.parse('2026-10-25T00:30:00Z'));
    expect(instantOf(autumn, 3, '02:30:00')).toBe(Date.parse('2026-10-25T01:30:00Z'));
    expect(clockAt(autumn, Date.parse('2026-10-25T01:30:05Z'))).toBe('02:30:05');
  });

  it('une heure saisie est cherchée à partir de l’heure affichée', () => {
    expect(instantOf(day(), 7, '08:10')).toBe(Date.parse('2026-06-10T06:10:00Z'));
    expect(instantOf(day(), 7, '06:10')).toBeNull();
    expect(instantOf(day(), 7, '')).toBeNull();
  });
});

describe('périodes écoutables', () => {
  const files = [
    { start: '2026-06-10T07:00:00+02:00', end: '2026-06-10T08:00:00+02:00' },
    { start: '2026-06-10T08:00:00.4+02:00', end: '2026-06-10T08:30:00+02:00' },
    { start: '2026-06-10T08:30:12+02:00', end: '2026-06-10T09:00:00+02:00' }
  ];
  const at = (time: string) => Date.parse(`2026-06-10T${time}+02:00`);

  it('joint les fichiers qui se suivent et s’arrête aux trous', () => {
    expect(playable(day({ files }))).toEqual([
      { start: at('07:00:00'), end: at('08:30:00') },
      { start: at('08:30:12'), end: at('09:00:00') }
    ]);
  });

  it('ne dépasse pas ce que la personne peut écouter', () => {
    const windows = [{ start: '2026-06-10T07:59:50+02:00', end: '2026-06-10T08:20:00+02:00' }];
    expect(playable(day({ files, windows }))).toEqual([
      { start: at('07:59:50'), end: at('08:20:00') }
    ]);
  });

  it('refuse un extrait trop long, à l’envers ou coupé par un trou', () => {
    const parts = playable(day({ files }));
    expect(checkExtract(parts, at('07:50:00'), at('08:10:00'))).toBeNull();
    expect(checkExtract(parts, at('08:29:00'), at('08:31:00'))).toBe('gap');
    expect(checkExtract(parts, at('08:10:00'), at('08:00:00'))).toBe('invalid');
    expect(checkExtract(parts, at('07:00:00'), at('08:00:01'))).toBe('invalid');
    expect(checkExtract(parts, null, at('08:00:01'))).toBe('invalid');
  });

  it('place une période dans son heure et écrit les adresses en UTC', () => {
    const hour = { start: at('08:00:00'), end: at('09:00:00') };
    expect(placeIn({ start: at('08:15:00'), end: at('08:30:00') }, hour)).toEqual({
      left: 25,
      width: 25
    });
    expect(audioUrl({ start: at('08:00:00'), end: at('08:01:00') }, true)).toBe(
      '/api/archive/audio?from=2026-06-10T06:00:00.000Z&to=2026-06-10T06:01:00.000Z&download=true'
    );
  });
});
