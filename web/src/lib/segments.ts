import type { Placement, Segment, Slot } from '#lib/api.ts';

export type SegmentState =
  | 'submitted'
  | 'approved'
  | 'scheduled'
  | 'rejected'
  | 'withdrawn'
  | 'expired'
  | 'aired'
  | 'partial'
  | 'missed';

/** Ce qu'on affiche : la preuve du passage l'emporte sur le statut. */
export function segmentState(segment: Pick<Segment, 'status' | 'outcome'>): SegmentState {
  if (segment.outcome === 'not_sent') return 'missed';
  return segment.outcome ?? segment.status;
}

export const toApprove = (list: Segment[]) =>
  list.filter(
    (segment) => segment.canApprove && segment.status === 'submitted' && segment.outcome === null
  );

/** Couleur de la pastille (app.css). */
export function stateClass(state: SegmentState): string {
  if (state === 'scheduled' || state === 'aired' || state === 'approved') return 'ok';
  return state === 'withdrawn' ? '' : 'wait';
}

/** « 2026-06-12 » et « 07:30:00 » deviennent « ven. 12/06 à 07:30 », sans changement de fuseau. */
export function localTime(date: string, time: string): string {
  const day = new Intl.DateTimeFormat('fr-FR', {
    weekday: 'short',
    day: '2-digit',
    month: '2-digit',
    timeZone: 'UTC'
  }).format(new Date(`${date}T00:00:00Z`));
  return `${day} à ${time.slice(0, 5)}`;
}

/** Un rendez-vous fixe l'heure, la tolérance et le mode. */
export function withSlot(placement: Placement, slot: Slot, date: string): Placement {
  return {
    ...placement,
    slotId: slot.id,
    date,
    time: slot.time.slice(0, 5),
    mode: slot.mode,
    toleranceMinutes: slot.toleranceMinutes
  };
}

/** L'adresse qui ouvre l'action d'une ligne du tableau de bord. */
export function actionQuery(line: {
  segmentId: string | null;
  slotId: string | null;
  date: string;
}): `?${string}` {
  if (line.segmentId) return `?segment=${line.segmentId}`;
  return `?slot=${line.slotId}&date=${line.date}`;
}

/** Rendez-vous demandé par l'adresse, s'il existe encore à cette date. */
export function presetFrom(query: Pick<URLSearchParams, 'get'>, slots: Slot[]) {
  const date = query.get('date') ?? '';
  const slot = slots.find((s) => s.id === query.get('slot') && s.next.includes(date));
  return slot ? { slot, date } : undefined;
}
