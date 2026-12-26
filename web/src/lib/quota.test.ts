import { describe, expect, it } from 'vitest';
import { daysLabel, periods, slotFrom, status } from './quota.ts';

describe('part francophone', () => {
  it('distingue le seuil tenu, incertain et manqué', () => {
    expect(status(0.4, 0.5, 40)).toBe('ok');
    expect(status(0.3, 0.45, 40)).toBe('uncertain');
    expect(status(0.3, 0.35, 40)).toBe('below');
    expect(status(null, null, 40)).toBe('none');
    expect(status(0.3, 0.3, null)).toBe('none');
  });

  it('calcule la semaine du lundi et le mois, sans décalage de fuseau', () => {
    expect(periods('2026-03-01')).toEqual({
      day: { from: '2026-03-01', to: '2026-03-01' },
      week: { from: '2026-02-23', to: '2026-03-01' },
      month: { from: '2026-03-01', to: '2026-03-31' }
    });
    expect(periods('2028-02-15').month.to).toBe('2028-02-29');
  });

  it('nomme les jours et reprend une tranche dans le formulaire', () => {
    expect(daysLabel(127)).toBe('Tous les jours');
    expect(daysLabel(0b110_0001)).toBe('Lun, Sam, Dim');
    const form = slotFrom({ name: 'Jour', start: '06:30:00', end: '22:30:00' } as never);
    expect([form.start, form.end]).toEqual(['06:30', '22:30']);
  });
});
