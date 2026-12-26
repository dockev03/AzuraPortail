import { request } from '#lib/api.ts';
import { t } from '#lib/i18n/index.ts';

export const minWeight = 1;
export const maxWeight = 25;

export interface Playlist {
  id: string;
  name: string;
  type: string;
  source: string;
  weight: number;
  enabled: boolean;
  jingle: boolean;
  attached: boolean;
  categoryId: string | null;
  feedError: string | null;
  fedAt: string | null;
  tracks: number;
  folderTracks: number;
  scheduled: boolean;
  forecast: boolean;
  share: number | null;
}

export interface Playlists {
  items: Playlist[];
  canWrite: boolean;
}

export type Settings = Pick<Playlist, 'name' | 'weight' | 'enabled'>;

export interface FeedPreview {
  added: number;
  removed: number;
  keptByFolder: number;
  categoryTracks: number;
}

export const percent = (value: number | null) =>
  value === null
    ? t('quota.no_value')
    : `${(value * 100).toLocaleString('fr-FR', { maximumFractionDigits: 1 })} %`;

/** Une alimentation n'a de sens que pour une playlist de titres rattachée. */
export const canBeFed = (playlist: Playlist) => playlist.attached && playlist.source === 'songs';

export const settingsOf = ({ name, weight, enabled }: Playlist): Settings => ({
  name,
  weight,
  enabled
});

const base = '/api/music/playlists';

export const playlists = () => request<Playlists>('GET', base);

export const createPlaylist = (name: string, weight: number) =>
  request<void>('POST', base, { name, weight });

export const savePlaylist = (id: string, settings: Settings, seen: Settings) =>
  request<void>('PUT', `${base}/${id}`, { settings, seen });

export const attachPlaylist = (id: string, attached: boolean) =>
  request<void>('POST', `${base}/${id}/${attached ? 'attach' : 'detach'}`);

export const previewFeed = (id: string, categoryId: string) =>
  request<FeedPreview>('GET', `${base}/${id}/feed?categoryId=${encodeURIComponent(categoryId)}`);

export const saveFeed = (id: string, categoryId: string | null) =>
  request<void>('PUT', `${base}/${id}/feed`, { categoryId });
