import { describe, expect, it } from 'vitest';
import type { Placement, Segment, Slot } from '#lib/api.ts';
import {
  actionQuery,
  localTime,
  presetFrom,
  segmentState,
  toApprove,
  withSlot
} from './segments.ts';

const segment = (change: Partial<Segment>) =>
  ({ status: 'submitted', outcome: null, canApprove: true, ...change }) as Segment;

describe('chroniques', () => {
  it('la preuve du passage l’emporte sur le statut', () => {
    expect(segmentState(segment({ status: 'scheduled', outcome: 'aired' }))).toBe('aired');
    expect(segmentState(segment({ status: 'approved', outcome: 'not_sent' }))).toBe('missed');
    expect(segmentState(segment({ status: 'scheduled' }))).toBe('scheduled');
  });

  it('seul ce qui attend encore, et que la personne peut valider, est proposé', () => {
    const list = [
      segment({}),
      segment({ canApprove: false }),
      segment({ status: 'approved' }),
      segment({ outcome: 'not_sent' })
    ];
    expect(toApprove(list)).toEqual([list[0]]);
  });

  it('la date et l’heure de la station sont affichées telles quelles', () => {
    expect(localTime('2026-06-12', '07:30:00')).toBe('ven. 12/06 à 07:30');
  });

  it('un rendez-vous fixe l’heure, la tolérance et le mode', () => {
    const slot = { id: 's', time: '07:30:00', mode: 'strict', toleranceMinutes: 5 } as Slot;
    expect(withSlot({} as Placement, slot, '2026-06-12')).toEqual({
      slotId: 's',
      date: '2026-06-12',
      time: '07:30',
      mode: 'strict',
      toleranceMinutes: 5
    });
  });
});

describe('tableau de bord', () => {
  const slots = [{ id: 'r1', next: ['2026-06-12'] }] as Slot[];

  it('ouvre la chronique ou le rendez-vous à remplir', () => {
    expect(actionQuery({ segmentId: 's1', slotId: 'r1', date: '2026-06-12' })).toBe('?segment=s1');
    expect(actionQuery({ segmentId: null, slotId: 'r1', date: '2026-06-12' })).toBe(
      '?slot=r1&date=2026-06-12'
    );
  });

  it("n'ouvre pas un rendez-vous inconnu à cette date", () => {
    expect(presetFrom(new URLSearchParams('slot=r1&date=2026-06-12'), slots)?.date).toBe(
      '2026-06-12'
    );
    expect(presetFrom(new URLSearchParams('slot=r1&date=2026-06-13'), slots)).toBeUndefined();
  });
});
