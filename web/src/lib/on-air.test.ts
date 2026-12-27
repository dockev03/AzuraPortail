import { describe, expect, it } from 'vitest';
import { t } from '#lib/i18n/index.ts';
import {
  ageNow,
  ageText,
  componentTone,
  encoderFlags,
  isStale,
  stationTime,
  watchedRows
} from './on-air.ts';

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

describe('supervision', () => {
  const row = {
    component: 'antenna_live',
    status: 'offline',
    reason: 'offline',
    value: null,
    ageSeconds: 0,
    alerted: false
  } as const;

  it('un studio éteint hors direct reste neutre', () => {
    expect(componentTone(row, false)).toBe('');
    expect(componentTone(row, true)).toBe('wait');
    expect(componentTone({ ...row, component: 'disk', status: 'down' }, false)).toBe('wait');
    expect(componentTone({ ...row, status: 'ok' }, false)).toBe('ok');
  });

  it('ne répète pas AzuraCast ni le plugin', () => {
    expect(watchedRows([row, { ...row, component: 'plugin' }])).toEqual([row]);
  });

  it('un encodeur muet n’annonce plus son ancien état', () => {
    const encoder = {
      name: 'Encodeur',
      ageSeconds: 0,
      online: true,
      streaming: true,
      silence: true,
      clipping: false,
      lufs: null,
      recording: false,
      standby: true,
      version: '2'
    };
    expect(encoderFlags(encoder).map((key) => t(key))).toEqual([
      'En diffusion',
      'Enregistrement arrêté',
      'Blanc',
      'PC de secours'
    ]);
    expect(encoderFlags({ ...encoder, online: false })).toEqual(['on_air.encoder_offline']);
  });
});
