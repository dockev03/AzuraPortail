import { request, type SoundVersion } from '#lib/api.ts';
import { t } from '#lib/i18n/index.ts';
import type { PreparedState } from '#lib/prepared-shows.ts';
import { uploadSound, type UploadOptions } from '#lib/upload.ts';

/** Émission enregistrée au studio (PAD-01, PAD-02). */
export type RecordingStatus = 'uploading' | 'analyzing' | 'rejected' | 'ready';

export interface RecordedSlot {
  recordingId: string | null;
  date: string;
  blockKey: string;
  show: string;
  title: string | null;
  start: string;
  end: string;
  status: RecordingStatus | null;
  frozenAt: string;
  frozen: boolean;
  slotGone: boolean;
  canWrite: boolean;
  state: PreparedState | null;
  /** Envoyée par AntennaLive (PAD-03). */
  fromStudio: boolean;
}

export interface RecordedTrack {
  offsetMs: number;
  title: string;
  artist: string | null;
}

export interface RecordedPart {
  id: string;
  position: number;
  adBreakAfter: boolean;
  status: 'processing' | 'ready' | 'rejected' | null;
  rejection: string | null;
  fileName: string | null;
  durationMs: number | null;
  versionId: string | null;
  versions: SoundVersion[];
  warnings: string[];
  receivedBytes: number | null;
  sizeBytes: number | null;
  tracks: RecordedTrack[];
  expectedAt: string | null;
  wontAir: boolean;
  airStatus: AirStatus | null;
  playedMs: number | null;
}

/** Preuve d'AzuraCast. */
export type AirStatus = 'aired' | 'partial' | 'missed' | 'cancelled';

/** Écran ou chronique prévu pendant l'émission. */
export interface RecordedScreen {
  planItemId: string;
  at: string;
  durationMs: number;
  kind: 'ad_break' | 'segment' | 'fallback';
  expectedAt: string | null;
  after: number | null;
  unplaced: boolean;
  airStatus: AirStatus | null;
}

export interface Recording {
  id: string;
  show: string;
  title: string;
  start: string;
  end: string;
  status: RecordingStatus;
  problems: (
    'too_long_for_slot' | 'too_short_for_slot' | 'slot_gone' | 'parts_cut' | 'screen_unplaced'
  )[];
  frozenAt: string;
  frozen: boolean;
  canWrite: boolean;
  partsMs: number;
  parts: RecordedPart[];
  screens: RecordedScreen[];
  fromStudio: boolean;
  state: PreparedState;
}

/** Où passe un écran, en une phrase. */
export function screenPlace(screen: RecordedScreen): string {
  if (screen.unplaced) return t('recorded.screen_unplaced');
  if (!screen.expectedAt || screen.after === null) return t('recorded.screen_outside');
  const place =
    screen.after < 0
      ? t('recorded.screen_first')
      : t('recorded.screen_after').replace('{number}', () => String(screen.after! + 1));
  return `${place}, ${t('recorded.expected').replace('{time}', () => screen.expectedAt!.slice(11, 16))}`;
}

const root = '/api/recorded-shows';

export const recordedSlots = () => request<{ items: RecordedSlot[] }>('GET', root);
export const recording = (id: string) => request<Recording>('GET', `${root}/${id}`);
export const createRecording = (date: string, blockKey: string) =>
  request<{ id: string }>('POST', root, { date, blockKey });
export const renameRecording = (id: string, title: string) =>
  request('PUT', `${root}/${id}`, { title });
export const deleteRecording = (id: string) => request('DELETE', `${root}/${id}`);
export const removePart = (id: string, partId: string) =>
  request('DELETE', `${root}/${id}/parts/${partId}`);
export const setAdBreak = (id: string, partId: string, adBreakAfter: boolean) =>
  request('PUT', `${root}/${id}/parts/${partId}`, { adBreakAfter });
export const orderParts = (id: string, partIds: string[]) =>
  request('PUT', `${root}/${id}/parts/order`, { partIds });
export const saveTracks = (id: string, partId: string, tracks: RecordedTrack[]) =>
  request('PUT', `${root}/${id}/parts/${partId}/tracks`, { tracks });
export const chooseVersion = (id: string, partId: string, versionId: string) =>
  request('PUT', `${root}/${id}/parts/${partId}/version`, { versionId });

export const sendPart = (partId: string, file: File, options: UploadOptions) =>
  uploadSound({ recordingPartId: partId }, file, options);

/** Une partie par fichier, dans l'ordre donné. */
export async function addParts(
  id: string,
  files: File[],
  progress: (name: string, ratio: number) => void
) {
  for (const file of files) {
    const part = await request<{ id: string }>('POST', `${root}/${id}/parts`);
    await sendPart(part.id, file, { progress: (ratio) => progress(file.name, ratio) });
  }
}

/** La liste dans son nouvel ordre, la partie visée montée ou descendue d'un rang. */
export function moved(ids: string[], id: string, step: -1 | 1): string[] {
  const from = ids.indexOf(id);
  const to = from + step;
  if (from < 0 || to < 0 || to >= ids.length) return ids;
  const next = [...ids];
  [next[from], next[to]] = [next[to]!, next[from]!];
  return next;
}

/** « 1:02:03 » ou « 2:03 » en millisecondes. Nul : illisible. */
export function parseTime(text: string): number | null {
  const match = /^(?:(\d+):)?(\d{1,3}):([0-5]\d)$/.exec(text.trim());
  if (!match) return null;
  const [, hours, minutes, seconds] = match;
  if (hours !== undefined && Number(minutes) > 59) return null;
  return (Number(hours ?? 0) * 3600 + Number(minutes) * 60 + Number(seconds)) * 1000;
}

export function formatTime(ms: number): string {
  const total = Math.floor(ms / 1000);
  const hours = Math.floor(total / 3600);
  const minutes = Math.floor(total / 60) % 60;
  const seconds = String(total % 60).padStart(2, '0');
  return hours
    ? `${hours}:${String(minutes).padStart(2, '0')}:${seconds}`
    : `${minutes}:${seconds}`;
}
