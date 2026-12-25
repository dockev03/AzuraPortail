import { describe, expect, it } from 'vitest';
import { extractUrl, stationStamp } from './report.ts';

describe('justificatif', () => {
  it('garde l’heure de la station, quel que soit le fuseau du navigateur', () => {
    expect(stationStamp('2026-10-25T02:30:00+02:00')).toBe('25/10/2026 02:30:00');
    expect(stationStamp('2026-10-25T02:30:00+01:00')).toBe('25/10/2026 02:30:00');
  });

  it('distingue l’écoute du téléchargement, qui va au journal', () => {
    expect(extractUrl('c', 'p')).toBe('/api/campaigns/c/report/passages/p/audio');
    expect(extractUrl('c', 'p', true)).toBe(
      '/api/campaigns/c/report/passages/p/audio?download=true'
    );
  });
});
