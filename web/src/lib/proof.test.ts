import { describe, expect, it } from 'vitest';
import { airedAt, closureFileUrl, extractUrl, proofFileUrl } from './proof.ts';

describe('justificatif', () => {
  it('garde l’heure de la station, décalage compris', () => {
    expect(airedAt({ at: '2026-10-25T02:30:00+02:00' })).toBe('25/10/2026 02:30:00 (+02:00)');
    expect(airedAt({ at: '2026-10-25T02:30:00.25+01:00' })).toBe('25/10/2026 02:30:00 (+01:00)');
    expect(airedAt({ at: null })).toBeNull();
  });

  it('ne demande que le passage, jamais une période', () => {
    expect(extractUrl('c', 'a')).toBe('/api/campaigns/c/proof/airings/a/audio');
    expect(extractUrl('c', 'a', true)).toBe('/api/campaigns/c/proof/airings/a/audio?download=true');
    expect(proofFileUrl('c', 'pdf')).toBe('/api/campaigns/c/proof/pdf');
  });

  it('exporte une clôture, ou toutes', () => {
    expect(closureFileUrl('json', 'c')).toBe('/api/campaigns/c/closure/json');
    expect(closureFileUrl('csv')).toBe('/api/closures/csv');
  });
});
