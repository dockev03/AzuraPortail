import { request, type VoiceMix } from '#lib/api.ts';

/** Émission voice-trackée préparée (VT-06, VT-07). */
export interface PreparedSlot {
  id: string | null;
  blockKey: string;
  date: string;
  start: string;
  end: string;
  show: string | null;
  clock: string;
  slotChanged: boolean;
  state: PreparedState | null;
}

/** Où en est la liste vis-à-vis de l’antenne (VT-08). */
export type PreparedState =
  | 'waiting'
  | 'ready'
  | 'on_air'
  | 'stopped'
  | 'unavailable'
  | 'ended'
  | 'hold_slot'
  | 'hold_empty'
  | 'hold_plugin'
  | 'aired'
  | 'partial'
  | 'missed';

const troubles: PreparedState[] = [
  'stopped',
  'unavailable',
  'hold_slot',
  'hold_empty',
  'hold_plugin',
  'partial',
  'missed'
];

/** Faut-il attirer l’attention sur cet état ? */
export const isTrouble = (state: PreparedState | null) =>
  state !== null && troubles.includes(state);

export type Warning =
  | 'unavailable'
  | 'forbidden'
  | 'title'
  | 'artist'
  | 'album'
  | 'sound_missing'
  | 'sound_expired'
  | 'sound_held'
  | 'covers_singing'
  | 'orphan'
  | 'needs_listening';

export interface PreparedItem {
  id: string;
  kind: 'track' | 'voice';
  at: string;
  trackId: string | null;
  title: string | null;
  artist: string | null;
  durationMs: number;
  gap: string | null;
  reserve: boolean;
  manual: boolean;
  soundId: string | null;
  versionId: string | null;
  mix: VoiceMix | null;
  warnings: Warning[];
  /** Preuve du journal. Nul : pas encore jugé. */
  state: 'aired' | 'partial' | 'missed' | 'cancelled' | null;
}

export interface PreparedEvent {
  kind: 'ad' | 'segment' | 'voice_track';
  at: string;
  label: string;
  durationMs: number;
  strict: boolean;
}

export interface Prepared {
  id: string;
  date: string;
  start: string;
  end: string;
  show: string | null;
  clock: string;
  revision: number;
  editable: boolean;
  slotChanged: boolean;
  frenchShare: number | null;
  frenchHighShare: number | null;
  items: PreparedItem[];
  events: PreparedEvent[];
  state: PreparedState;
}

export type Row = { item: PreparedItem; event?: never } | { event: PreparedEvent; item?: never };

/** La liste et, à leur heure, les écrans et chroniques : chacun avant la première ligne qui le suit. */
export function rowsOf(list: Pick<Prepared, 'items' | 'events'>): Row[] {
  const waiting = [...list.events];
  const rows: Row[] = [];
  for (const item of list.items) {
    // Une voix colle à ses deux titres : rien ne s’intercale avant elle.
    while (item.kind === 'track' && waiting.length && waiting[0].at <= item.at) {
      rows.push({ event: waiting.shift()! });
    }
    rows.push({ item });
  }
  return [...rows, ...waiting.map((event) => ({ event }))];
}

/** Titres qui entourent cette voix, ou la place après cette ligne. Nul : il en manque un. */
export function neighbours(items: PreparedItem[], previousIndex: number, nextIndex: number) {
  const [previous, next] = [items[previousIndex], items[nextIndex]];
  const usable = (item?: PreparedItem) => item?.kind === 'track' && item.trackId !== null;
  return usable(previous) && usable(next) ? { previous, next } : null;
}

/** Une voix peut-elle suivre cette ligne ? */
export const canPlaceVoice = (items: PreparedItem[], index: number) =>
  neighbours(items, index, index + 1) !== null;

/** Un titre ne monte ou ne descend que parmi les titres. */
export function canMove(items: PreparedItem[], id: string, step: -1 | 1): boolean {
  const titles = items.filter((item) => item.kind === 'track');
  const index = titles.findIndex((item) => item.id === id);
  return index >= 0 && index + step >= 0 && index + step < titles.length;
}

export const songLabel = (item: Pick<PreparedItem, 'artist' | 'title'>) =>
  [item.artist, item.title].filter(Boolean).join(' - ');

const base = '/api/prepared-shows';

export const preparedSlots = () => request<{ slots: PreparedSlot[] }>('GET', base);
export const prepared = (id: string) => request<Prepared>('GET', `${base}/${id}`);
export const prepare = (date: string, blockKey: string) =>
  request<{ id: string }>('POST', base, { date, blockKey });
export const deletePrepared = (id: string) => request<void>('DELETE', `${base}/${id}`);

export const addTitle = (
  id: string,
  revision: number,
  afterId: string | null,
  trackId: string,
  confirm: boolean
) => request<void>('POST', `${base}/${id}/titles`, { revision, afterId, trackId, confirm });

export const replaceTitle = (
  id: string,
  revision: number,
  itemId: string,
  trackId: string,
  confirm: boolean
) => request<void>('PUT', `${base}/${id}/titles/${itemId}`, { revision, trackId, confirm });

export const moveTitle = (
  id: string,
  revision: number,
  itemId: string,
  step: -1 | 1,
  confirm: boolean
) => request<void>('POST', `${base}/${id}/titles/${itemId}/move`, { revision, step, confirm });

export const removeTitle = (id: string, revision: number, itemId: string, confirm: boolean) =>
  request<void>('DELETE', `${base}/${id}/titles/${itemId}?revision=${revision}&confirm=${confirm}`);

export const addVoice = (
  id: string,
  revision: number,
  afterId: string,
  soundId: string,
  mix: VoiceMix | null
) => request<void>('POST', `${base}/${id}/voices`, { revision, afterId, soundId, mix });

export const setVoice = (id: string, revision: number, itemId: string, mix: VoiceMix | null) =>
  request<void>('PUT', `${base}/${id}/voices/${itemId}`, { revision, mix });

export const removeVoice = (id: string, revision: number, itemId: string) =>
  request<void>('DELETE', `${base}/${id}/voices/${itemId}?revision=${revision}`);
