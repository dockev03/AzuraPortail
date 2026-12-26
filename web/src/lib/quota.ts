import { request } from '#lib/api.ts';
import { t, type MessageKey } from '#lib/i18n/index.ts';

export interface QuotaRow {
  id: string | null;
  name: string | null;
  days: number;
  start: string;
  end: string;
  threshold: number | null;
  aired: { french: number; other: number; unknown: number; instrumental: number };
  share: number | null;
  highShare: number | null;
  forecastShare: number | null;
  forecastHighShare: number | null;
  excluded: number;
  unidentified: number;
}

export interface Quota {
  from: string;
  to: string;
  today: string;
  canEditSlots: boolean;
  data: {
    rows: QuotaRow[];
    unknownTracks: { id: string; title: string; artist: string; plays: number }[];
    unknownInRotation: number;
    ignoredPlaylists: string[];
    incomplete: boolean;
  };
}

export interface SlotForm {
  name: string;
  /** Un bit par jour, lundi en premier. */
  days: number;
  start: string;
  end: string;
  threshold: number | null;
}

export const emptySlot = (): SlotForm => ({
  name: '',
  days: 127,
  start: '00:00',
  end: '00:00',
  threshold: null
});

export const slotFrom = (row: QuotaRow): SlotForm => ({
  name: row.name ?? '',
  days: row.days,
  start: row.start.slice(0, 5),
  end: row.end.slice(0, 5),
  threshold: row.threshold
});

export const weekdays = [
  'slots.monday',
  'slots.tuesday',
  'slots.wednesday',
  'slots.thursday',
  'slots.friday',
  'slots.saturday',
  'slots.sunday'
] as const satisfies readonly MessageKey[];

export const daysLabel = (days: number) =>
  days === 127
    ? t('quota.every_day')
    : weekdays
        .filter((_, index) => days & (1 << index))
        .map((key) => t(key))
        .join(', ');

export type Status = 'ok' | 'uncertain' | 'below' | 'none';

/** « uncertain » : le seuil dépend des titres sans langue. */
export function status(
  share: number | null,
  high: number | null,
  threshold: number | null
): Status {
  if (threshold === null || share === null || high === null) return 'none';
  if (share * 100 >= threshold) return 'ok';
  return high * 100 >= threshold ? 'uncertain' : 'below';
}

const shift = (day: string, days: number) => {
  const date = new Date(`${day}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
};

/** Périodes usuelles, calculées sur la date de la station. */
export function periods(today: string) {
  const monday = shift(today, -((new Date(`${today}T00:00:00Z`).getUTCDay() + 6) % 7));
  const first = `${today.slice(0, 7)}-01`;
  const next = new Date(`${first}T00:00:00Z`);
  next.setUTCMonth(next.getUTCMonth() + 1);
  return {
    day: { from: today, to: today },
    week: { from: monday, to: shift(monday, 6) },
    month: { from: first, to: shift(next.toISOString().slice(0, 10), -1) }
  };
}

export const quota = (from: string, to: string) => {
  const parameters = new URLSearchParams();
  if (from) parameters.set('from', from);
  if (to) parameters.set('to', to);
  const text = parameters.toString();
  return request<Quota>('GET', `/api/music/quota${text ? `?${text}` : ''}`);
};

export const saveSlot = (id: string | null, form: SlotForm) =>
  id
    ? request<void>('PUT', `/api/music/quota/slots/${id}`, form)
    : request<void>('POST', '/api/music/quota/slots', form);

export const deleteSlot = (id: string) => request<void>('DELETE', `/api/music/quota/slots/${id}`);
