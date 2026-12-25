import { request } from '#lib/api.ts';

export interface Branding {
  name: string;
  slogan: string | null;
  language: string;
  timeZone: string | null;
  logoLight: string | null;
  logoDark: string | null;
  icon: string | null;
}

export interface Identity {
  name: string;
  slogan: string | null;
  timeZone: string;
  language: string;
}

export interface Theme {
  primary: string;
  secondary: string;
  appearance: 'auto' | 'light' | 'dark';
  radius: 'small' | 'medium' | 'large';
  density: 'compact' | 'comfortable' | 'spacious';
}

export interface ThemeView {
  settings: Theme;
  warnings: ('primary_adjusted' | 'secondary_darkened' | 'primary_looks_like_alert')[];
  light: Record<string, string>;
  dark: Record<string, string>;
}

/** Volume visé : LUFS intégrés et crête vraie en dBTP. */
export interface Loudness {
  lufs: number;
  peakDb: number;
}

export interface StationSettings {
  identity: Identity;
  theme: ThemeView;
  logoLight: string | null;
  logoDark: string | null;
  icon: string | null;
  customIcon: boolean;
  loudness: Loudness;
  emptySlotAlertMinutes: number;
  adMinAiredPercent: number;
  archiveRetentionDays: number;
}

export type ImageKind = 'logo-light' | 'logo-dark' | 'icon';

const fallback: Branding = {
  name: 'AzuraPortail',
  slogan: null,
  language: 'fr',
  timeZone: null,
  logoLight: null,
  logoDark: null,
  icon: null
};

/** Portail injoignable : la page s'affiche quand même, sans la charte. */
export const branding = () => request<Branding>('GET', '/api/branding').catch(() => fallback);

export const stationSettings = () => request<StationSettings>('GET', '/api/settings/station');

export const saveIdentity = (identity: Identity) =>
  request<void>('PUT', '/api/settings/station', identity);

export const saveLoudness = (loudness: Loudness) =>
  request<void>('PUT', '/api/settings/loudness', loudness);

export const saveSegmentSettings = (emptySlotAlertMinutes: number) =>
  request<void>('PUT', '/api/settings/segments', { emptySlotAlertMinutes });

export const saveAdSettings = (minAiredPercent: number) =>
  request<void>('PUT', '/api/settings/ads', { minAiredPercent });

export const saveArchiveSettings = (retentionDays: number) =>
  request<void>('PUT', '/api/settings/archive', { retentionDays });

export const previewTheme = (theme: Theme) =>
  request<ThemeView>('POST', '/api/settings/theme/preview', theme);

export const saveTheme = (theme: Theme) => request<void>('PUT', '/api/settings/theme', theme);

export const resetTheme = () => request<void>('DELETE', '/api/settings/theme');

export const uploadImage = (kind: ImageKind, file: Blob) =>
  request<void>('PUT', `/api/settings/images/${kind}`, file);

export const removeImage = (kind: ImageKind) =>
  request<void>('DELETE', `/api/settings/images/${kind}`);

export const importTheme = (file: Blob) =>
  request<{ theme: ThemeView; ignoredColors: boolean }>('POST', '/api/settings/theme/import', file);
