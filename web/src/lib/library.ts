import { request } from '#lib/api.ts';
import { t, type MessageKey } from '#lib/i18n/index.ts';

export interface Track {
  id: string;
  title: string;
  artist: string;
  album: string;
  genre: string;
  isrc: string;
  label: string | null;
  composer: string | null;
  language: string | null;
  bpm: number | null;
  energy: number | null;
  categoryId: string | null;
  tags: string[];
  path: string;
  lengthMs: number;
  retiredAt: string | null;
  updatedAt: string;
  isDuplicate: boolean;
}

export interface Library {
  items: Track[];
  total: number;
  pageSize: number;
  counts: { active: number; unknownLanguage: number; duplicates: number; retired: number };
  languages: string[];
  tags: string[];
  sync: { lastSuccessAt: string | null; error: string | null };
  canWrite: boolean;
}

export interface TrackDetail {
  track: Track;
  duplicates: { id: string; title: string; artist: string; path: string; lengthMs: number }[];
  plays: number;
  lastPlayedAt: string | null;
}

export interface Category {
  id: string;
  name: string;
  tracks: number;
  excludedFromQuota: boolean;
  /** Écart titre propre, en minutes. Nul : celui de la station. */
  titleRestMinutes: number | null;
}

export interface Filters {
  q: string;
  status: 'active' | 'duplicates' | 'retired';
  category: string;
  language: string;
  tag: string;
  page: number;
}

export type TrackSheet = Pick<
  Track,
  | 'title'
  | 'artist'
  | 'album'
  | 'genre'
  | 'isrc'
  | 'label'
  | 'composer'
  | 'language'
  | 'bpm'
  | 'energy'
  | 'categoryId'
  | 'tags'
>;

/** Identifiant vide : « sans catégorie » en filtre, « effacer » en édition en masse. */
export const none = '00000000-0000-0000-0000-000000000000';

export const unknownLanguage = 'unknown';

/** Langues proposées à la saisie. Une autre, venue d'un fichier, reste affichée par son code. */
export const languages = ['fr', 'en', 'es', 'de', 'it', 'pt', 'ar', 'zxx'];

export const languageName = (code: string) =>
  languages.includes(code) ? t(`language.${code}` as MessageKey) : code;

export function query(filters: Filters): string {
  const parameters = new URLSearchParams();
  for (const [name, value] of Object.entries(filters)) {
    const usual = (name === 'status' && value === 'active') || (name === 'page' && value === 1);
    if (value && !usual) parameters.set(name, String(value));
  }
  const text = parameters.toString();
  return text ? `?${text}` : '';
}

export function filtersFrom(parameters: URLSearchParams): Filters {
  const status = parameters.get('status');
  return {
    q: parameters.get('q') ?? '',
    status: status === 'duplicates' || status === 'retired' ? status : 'active',
    category: parameters.get('category') ?? '',
    language: parameters.get('language') ?? '',
    tag: parameters.get('tag') ?? '',
    page: Math.max(1, Math.trunc(Number(parameters.get('page'))) || 1)
  };
}

export const splitTags = (text: string) =>
  text
    .split(',')
    .map((tag) => tag.trim())
    .filter(Boolean);

export interface BulkForm {
  artist: string;
  album: string;
  genre: string;
  label: string;
  composer: string;
  /** Vide : inchangée ; `unknown` : effacer. */
  language: string;
  category: string;
  bpm: number | null;
  energy: number | null;
  addTags: string;
  removeTags: string;
}

export const emptyBulk = (): BulkForm => ({
  artist: '',
  album: '',
  genre: '',
  label: '',
  composer: '',
  language: '',
  category: '',
  bpm: null,
  energy: null,
  addTags: '',
  removeTags: ''
});

/** Seuls les champs remplis partent : un champ laissé vide ne change rien. */
export function changesOf(form: BulkForm) {
  const changes: Record<string, string | number | string[]> = {};
  for (const name of ['artist', 'album', 'genre', 'label', 'composer'] as const) {
    if (form[name].trim()) changes[name] = form[name].trim();
  }
  if (form.language) changes.language = form.language === unknownLanguage ? '' : form.language;
  if (form.category) changes.categoryId = form.category;
  if (form.bpm !== null) changes.bpm = form.bpm;
  if (form.energy !== null) changes.energy = form.energy;
  if (splitTags(form.addTags).length) changes.addTags = splitTags(form.addTags);
  if (splitTags(form.removeTags).length) changes.removeTags = splitTags(form.removeTags);
  return changes;
}

export const library = (filters: Filters) =>
  request<Library>('GET', `/api/music/tracks${query(filters)}`);

export const trackDetail = (id: string) => request<TrackDetail>('GET', `/api/music/tracks/${id}`);

export const saveTrack = (id: string, sheet: TrackSheet, updatedAt: string) =>
  request<void>('PUT', `/api/music/tracks/${id}`, { sheet, updatedAt });

export const bulkTracks = (ids: string[], form: BulkForm) =>
  request<{ updated: number; failures: { id: string; label: string; code: string }[] }>(
    'POST',
    '/api/music/tracks/bulk',
    { ids, changes: changesOf(form) }
  );

export const categories = () => request<Category[]>('GET', '/api/music/categories');

export const addCategory = (name: string) =>
  request<Category>('POST', '/api/music/categories', { name });

export const setCategoryQuota = (id: string, excluded: boolean) =>
  request<void>('PUT', `/api/music/categories/${id}/quota`, { excluded });

export const deleteCategory = (id: string) =>
  request<void>('DELETE', `/api/music/categories/${id}`);

export const syncLibrary = () => request<void>('POST', '/api/music/sync');
