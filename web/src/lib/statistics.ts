import { request } from '#lib/api.ts';
import type { MessageKey } from '#lib/i18n/index.ts';

export const audienceViews = ['show', 'segment', 'hour'] as const;
export type AudienceView = (typeof audienceViews)[number];

export interface AudienceRow {
  start: string;
  end: string;
  showId: string | null;
  label: string | null;
  average: number | null;
  maximum: number | null;
  taken: number;
  expected: number;
  incomplete: boolean;
  reference: number | null;
  referenceWeeks: number;
  delta: number | null;
}

export interface Audience {
  from: string;
  to: string;
  view: AudienceView;
  weeks: number;
  canSeeHours: boolean;
  rows: AudienceRow[];
}

/** Valeur réelle à la française ; nulle : « non disponible », jamais zéro. */
export const figure = (value: number | null, unknown: string) =>
  value === null ? unknown : value.toLocaleString('fr-FR', { maximumFractionDigits: 1 });

/** L'écart en auditeurs d'abord : un pourcentage seul tromperait sur une petite audience. */
export function difference(delta: number | null, reference: number | null) {
  if (delta === null || reference === null) return null;
  const sign = delta > 0 ? '+' : '';
  const listeners = `${sign}${figure(delta, '')}`;
  return reference >= 10
    ? `${listeners} (${sign}${Math.round((delta / reference) * 100)} %)`
    : listeners;
}

/** « 07:00 » d'un instant donné à l'heure de la station. */
export const clockTime = (iso: string) => iso.slice(11, 16);

export const dayOf = (iso: string) => `${iso.slice(8, 10)}/${iso.slice(5, 7)}/${iso.slice(0, 4)}`;

const query = (values: Record<string, string>) =>
  new URLSearchParams(Object.entries(values).filter(([, value]) => value !== '')).toString();

export const audienceQuery = (filter: { view: string; from: string; to: string; weeks: string }) =>
  query(filter);

export const audience = (parameters: string) =>
  request<Audience>('GET', `/api/statistics/audience?${parameters}`);

export const airLogFields = [
  'date',
  'start_time',
  'end_time',
  'utc_offset',
  'title',
  'artist',
  'composer',
  'album',
  'genre',
  'isrc',
  'label',
  'duration',
  'track_length',
  'mode',
  'cut',
  'kind',
  'proof',
  'missing',
  'count',
  'total_duration',
  'text'
] as const;
export type AirLogField = (typeof airLogFields)[number];
export type Grouping = 'play' | 'title';

export const fieldKey = (field: string) => `airlog.field.${field}` as MessageKey;

const perPlay = [
  'date',
  'start_time',
  'end_time',
  'utc_offset',
  'duration',
  'mode',
  'cut',
  'proof'
];
const perTitle = ['count', 'total_duration'];

/** Mêmes règles que le serveur, qui reste juge. */
export const fieldsFor = (grouping: Grouping) =>
  airLogFields.filter(
    (field) => !(grouping === 'title' ? perPlay : perTitle).includes(field as string)
  );

export interface AirLogColumn {
  field: AirLogField;
  header: string;
  value?: string | null;
}

export interface AirLogLayout {
  columns: AirLogColumn[];
  grouping: Grouping;
  separator: 'semicolon' | 'comma' | 'tab';
  dateFormat: 'dmy' | 'iso';
  durationFormat: 'clock' | 'seconds';
  hasHeader: boolean;
}

export interface AirLogFormat {
  id: string | null;
  name: string;
  layout: AirLogLayout;
}

export const emptyFormat = (): AirLogFormat => ({
  id: null,
  name: '',
  layout: {
    columns: [],
    grouping: 'play',
    separator: 'semicolon',
    dateFormat: 'dmy',
    durationFormat: 'clock',
    hasHeader: true
  }
});

/** Déplace une colonne d'un cran ; aux bords, rien ne bouge. */
export function move<T>(items: T[], index: number, by: -1 | 1): T[] {
  const target = index + by;
  if (target < 0 || target >= items.length) return items;
  const copy = [...items];
  [copy[index], copy[target]] = [copy[target]!, copy[index]!];
  return copy;
}

/** Les colonnes sans objet pour ce groupement disparaissent. */
export const regroup = (layout: AirLogLayout, grouping: Grouping): AirLogLayout => ({
  ...layout,
  grouping,
  columns: layout.columns.filter((column) => fieldsFor(grouping).includes(column.field))
});

export interface AirLogLine {
  start: string;
  end: string | null;
  title: string;
  artist: string;
  composer: string;
  isrc: string;
  label: string;
  /** Nulle : titre déclaré, de durée inconnue. */
  duration: string | null;
  live: boolean;
  cut: boolean;
  declared: boolean;
}

export interface AirLog {
  from: string;
  to: string;
  total: number;
  lines: AirLogLine[];
  gaps: { kind: 'collect' | 'silence' | 'live'; start: string; end: string }[];
  incomplete: {
    trackId: string | null;
    title: string;
    artist: string;
    plays: number;
    fields: string[];
  }[];
  incompleteTotal: number;
  formats: AirLogFormat[];
}

/** « 00:03:25.4000000 » : la fraction de seconde n'a pas sa place à l'écran. */
export const shortDuration = (value: string) => value.replace(/\.\d+$/, '');

export const logQuery = (filter: { from: string; to: string; dressing: boolean }) =>
  query({ from: filter.from, to: filter.to, dressing: filter.dressing ? 'true' : '' });

export const airLog = (parameters: string) =>
  request<AirLog>('GET', `/api/airlog${parameters ? `?${parameters}` : ''}`);

export const saveFormat = (format: AirLogFormat) => {
  const body = { name: format.name, layout: format.layout };
  return format.id
    ? request<void>('PUT', `/api/airlog/formats/${format.id}`, body)
    : request<{ id: string }>('POST', '/api/airlog/formats', body);
};

export const deleteFormat = (id: string) => request<void>('DELETE', `/api/airlog/formats/${id}`);
