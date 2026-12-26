import { request } from '#lib/api.ts';
import { t } from '#lib/i18n/index.ts';

export interface Clock {
  id: string;
  name: string;
  /** Catégories dans l'ordre. Nulle : catégorie supprimée. */
  slots: (string | null)[];
  inUse: boolean;
}

export interface Rules {
  titleMinutes: number;
  artistMinutes: number;
  albumMinutes: number;
}

export interface Clocks {
  clocks: Clock[];
  rules: Rules;
  canWrite: boolean;
}

export interface Pick {
  id: string | null;
  position: number;
  categoryId: string | null;
  category: string | null;
  trackId: string | null;
  title: string | null;
  artist: string | null;
  at: string;
  reserve: boolean;
  relaxed: 'none' | 'album' | 'artist' | 'title';
  gap: 'no_category' | 'no_track' | 'forbidden' | null;
  lastPlayedAt: string | null;
  candidates: number;
  eligible: number;
  pinned: boolean;
  pinLost: boolean;
  status: 'planned' | 'synced' | 'aired' | 'partial' | 'missed' | 'cancelled' | null;
}

export interface PlannedHour {
  id: string;
  start: string;
  end: string;
  clock: string;
  canEdit: boolean;
  picks: Pick[];
}

export interface MusicPlan {
  today: string;
  hours: PlannedHour[];
  canWrite: boolean;
}

export interface ForbiddenWindow {
  /** Un bit par jour, lundi en premier. */
  days: number;
  start: string;
  end: string;
}

export const maxSlots = 60;
export const maxTitleMinutes = 72 * 60;
export const maxOtherMinutes = 24 * 60;

/** Pourquoi ce titre, ou pourquoi l'emplacement est vide. */
export function explain(pick: Pick, date: (iso: string) => string): string {
  if (pick.gap) return t(`clocks.gap_${pick.gap}`);
  const parts = [
    pick.pinned
      ? t('clocks.why_pinned')
      : t('clocks.why_choice')
          .replace('{eligible}', () => String(pick.eligible))
          .replace('{candidates}', () => String(pick.candidates)),
    pick.lastPlayedAt
      ? t('clocks.why_last').replace('{date}', () => date(pick.lastPlayedAt!))
      : t('clocks.why_never')
  ];
  if (pick.relaxed !== 'none') parts.push(t(`clocks.relaxed_${pick.relaxed}`));
  if (pick.pinLost) parts.push(t('clocks.pin_lost'));
  return parts.join(' ');
}

/** À regarder : règle levée, emplacement vide ou titre figé perdu. */
export const needsAttention = (pick: Pick) =>
  pick.gap !== null || pick.relaxed !== 'none' || pick.pinLost;

/** Déplace un emplacement d'un rang. Hors de la liste : rien ne change. */
export function moveSlot<T>(slots: T[], index: number, step: -1 | 1): T[] {
  const target = index + step;
  if (target < 0 || target >= slots.length) return slots;
  const next = [...slots];
  [next[index], next[target]] = [next[target], next[index]];
  return next;
}

export const clocks = () => request<Clocks>('GET', '/api/music/clocks');

export const saveClock = (id: string | null, name: string, slots: (string | null)[]) =>
  id
    ? request<void>('PUT', `/api/music/clocks/${id}`, { name, slots })
    : request<void>('POST', '/api/music/clocks', { name, slots });

export const deleteClock = (id: string) => request<void>('DELETE', `/api/music/clocks/${id}`);

export const previewClock = (id: string) =>
  request<Pick[]>('GET', `/api/music/clocks/${id}/preview`);

export const saveRules = (rules: Rules) => request<void>('PUT', '/api/music/rotation-rules', rules);

export const saveRest = (categoryId: string, minutes: number | null) =>
  request<void>('PUT', `/api/music/categories/${categoryId}/rest`, { minutes });

export const forbidden = (trackId: string) =>
  request<ForbiddenWindow[]>('GET', `/api/music/tracks/${trackId}/forbidden`);

export const saveForbidden = (trackId: string, windows: ForbiddenWindow[]) =>
  request<void>('PUT', `/api/music/tracks/${trackId}/forbidden`, windows);

export const musicPlan = () => request<MusicPlan>('GET', '/api/music/plan');

export const regenerate = (hourId: string) =>
  request<void>('POST', `/api/music/plan/hours/${hourId}/regenerate`);

export const pinTrack = (pickId: string, trackId: string) =>
  request<void>('PUT', `/api/music/plan/picks/${pickId}`, { trackId });

export const releasePick = (pickId: string) =>
  request<void>('DELETE', `/api/music/plan/picks/${pickId}`);
