import { request } from '#lib/api.ts';
import { maxFadeMs, minDurationMs } from '#lib/edits.ts';

/** Points de repère (MUS-06), en millisecondes. Mêmes règles que `CuePoints` côté serveur. */
export interface CuePoints {
  cueInMs: number | null;
  cueOutMs: number | null;
  /** Les fondus sont des durées. */
  fadeInMs: number | null;
  fadeOutMs: number | null;
  startNextMs: number | null;
  introEndMs: number | null;
  outroStartMs: number | null;
}

export type CueKey = keyof CuePoints;

export interface CueSheet {
  points: CuePoints;
  lengthMs: number;
  amplifyDb: number | null;
  /** Gain que le portail poserait sous AutoCue. */
  gainDb: number | null;
  /** `null` : inconnu. */
  autoCue: boolean | null;
  queued: boolean;
  sound: 'ready' | 'preparing' | 'unreadable';
  /** Points de la dernière synchronisation : AzuraCast n'a pas pu être relu. */
  error: string | null;
}

/** Dans l'ordre d'un titre. */
export const cueKeys = [
  'cueInMs',
  'fadeInMs',
  'introEndMs',
  'outroStartMs',
  'startNextMs',
  'fadeOutMs',
  'cueOutMs'
] as const satisfies CueKey[];

const portalKeys: CueKey[] = ['introEndMs', 'outroStartMs'];

export const isFade = (key: CueKey) => key === 'fadeInMs' || key === 'fadeOutMs';

export const hasAirPoint = (points: CuePoints) =>
  cueKeys.some((key) => !portalKeys.includes(key) && points[key] !== null);

export const startOf = (points: CuePoints) => points.cueInMs ?? 0;

export const endOf = (points: CuePoints, length: number) => points.cueOutMs ?? length;

/** Où un point se voit sur la forme d'onde : un fondu, là où il finit ou commence. */
export function markerMs(points: CuePoints, key: CueKey, length: number): number | null {
  const value = points[key];
  if (value === null) return null;
  if (key === 'fadeInMs') return startOf(points) + value;
  if (key === 'fadeOutMs') return endOf(points, length) - value;
  return value;
}

/** Pose un point à cet endroit du titre. */
export function place(points: CuePoints, key: CueKey, ms: number, length: number): CuePoints {
  const at = Math.min(Math.max(Math.round(ms), 0), length);
  const fade = (value: number) => Math.min(Math.max(value, 0), maxFadeMs);
  if (key === 'fadeInMs') return { ...points, fadeInMs: fade(at - startOf(points)) };
  if (key === 'fadeOutMs') return { ...points, fadeOutMs: fade(endOf(points, length) - at) };
  return { ...points, [key]: at };
}

/** Durée à l'antenne : de l'entrée au départ du titre suivant. */
export function airedMs(points: CuePoints, length: number): number {
  const fadeStart = endOf(points, length) - (points.fadeOutMs ?? 0);
  return Math.min(points.startNextMs ?? fadeStart, fadeStart) - startOf(points);
}

export type CueProblem = 'bounds' | 'fades' | 'outside' | 'intro' | 'too_short';

/** Ce qu'AzuraCast accepterait sans rien dire, puis ignorerait à l'antenne. */
export function problemOf(points: CuePoints, length: number): CueProblem | undefined {
  const [start, end] = [startOf(points), endOf(points, length)];
  if (start < 0 || end > length || start >= end) return 'bounds';
  if ((points.fadeInMs ?? 0) + (points.fadeOutMs ?? 0) > end - start) return 'fades';
  const inside = [points.startNextMs, points.introEndMs, points.outroStartMs];
  if (inside.some((ms) => ms !== null && (ms < start || ms > end))) return 'outside';
  if ((points.introEndMs ?? start) > (points.outroStartMs ?? end)) return 'intro';
  if (airedMs(points, length) < Math.min(minDurationMs, length)) return 'too_short';
}

/** Chevauchement au-delà duquel l'enchaînement dépend du titre suivant (réglage d'origine d'AzuraCast). */
const defaultCrossMs = 3000;

export type CueState =
  'unset' | 'autocue' | 'unsaved' | 'portal' | 'unknown' | 'next_play' | 'limited' | 'applied';

/** Ce que devient un point à l'antenne H24. */
export function stateOf(sheet: CueSheet, points: CuePoints, key: CueKey): CueState {
  const value = points[key];
  if (value !== sheet.points[key]) return 'unsaved';
  if (value === null) {
    const automatic = sheet.autoCue && !hasAirPoint(points) && !portalKeys.includes(key);
    return automatic ? 'autocue' : 'unset';
  }
  if (portalKeys.includes(key)) return 'portal';
  if (sheet.error) return 'unknown';
  if (sheet.queued) return 'next_play';
  const overlap = endOf(points, sheet.lengthMs) - (points.startNextMs ?? 0);
  return key === 'startNextMs' && overlap > defaultCrossMs ? 'limited' : 'applied';
}

export type GainNotice = 'kept' | 'added' | 'measuring' | 'unmeasured' | 'unknown';

/** Un repère coupe AutoCue pour le titre, gain compris : ce que le portail fait pour le volume. */
export function gainNotice(sheet: CueSheet, points: CuePoints): GainNotice | undefined {
  if (!hasAirPoint(points) || sheet.autoCue === false) return undefined;
  if (sheet.autoCue === null) return 'unknown';
  if (sheet.amplifyDb !== null) return 'kept';
  if (sheet.gainDb !== null) return 'added';
  return sheet.sound === 'preparing' ? 'measuring' : 'unmeasured';
}

export const cueBase = (id: string) => `/api/music/tracks/${id}`;

export const cueSheet = (id: string) => request<CueSheet>('GET', `${cueBase(id)}/cues`);

export const saveCues = (id: string, points: CuePoints, seen: CuePoints) =>
  request<void>('PUT', `${cueBase(id)}/cues`, { points, seen });
