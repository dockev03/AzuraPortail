import { describe, expect, it } from 'vitest';
import { reportLink, reportQuery, sending } from './reports.ts';

describe('rapports d’émission', () => {
  it('désigne un créneau par sa date et sa clé', () => {
    expect(reportLink({ date: '2026-06-10', key: 'abc' })).toBe('/api/reports/2026-06-10/abc/pdf');
    expect(reportQuery({ from: '2026-06-01', to: '' })).toBe('from=2026-06-01');
  });

  it('ne présente pas comme envoyé un rapport sans destinataire', () => {
    expect(sending({ sentAt: null, recipients: null })).toBe('reports.not_sent');
    expect(sending({ sentAt: '2026-06-10T08:05:00+02:00', recipients: 0 })).toBe('reports.nobody');
    expect(sending({ sentAt: '2026-06-10T08:05:00+02:00', recipients: 2 })).toBe('reports.sent');
  });
});
