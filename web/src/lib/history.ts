import { request } from '#lib/api.ts';
import type { MessageKey } from '#lib/i18n/index.ts';
import { t } from '#lib/i18n/index.ts';

export const spans = ['day', 'week', 'month'] as const;
export type Span = (typeof spans)[number];

export const metrics = ['listeners', 'connections', 'hours'] as const;
export type Metric = (typeof metrics)[number];

export const dimensions = ['country', 'region', 'city', 'device', 'os', 'client', 'bot'] as const;
export type Dimension = (typeof dimensions)[number];

export type Cause = 'expired' | 'purged' | 'unproven' | 'pending' | 'no_record';

export interface Counts {
  listeners: number;
  connections: number;
  listenSeconds: number;
}

/** `audience` nulle : un trou, dont `cause` dit la raison. Jamais un zéro. */
export interface Figures {
  startsOn: string;
  endsOn: string;
  cause: Cause | null;
  coverage: number | null;
  airSeconds: number | null;
  audience: Counts | null;
  bots: Counts | null;
}

export interface Line {
  country: string | null;
  region: string | null;
  value: string;
  counts: Counts;
}

export interface Period {
  figures: Figures;
  yearBefore: Figures | null;
  delta: Counts | null;
  breakdown: Line[] | null;
}

export interface Average {
  days: number;
  calendarDays: number;
  coverage: number | null;
  listeners: number | null;
  connections: number | null;
  listenSeconds: number | null;
}

export interface History {
  showId: string | null;
  showName: string | null;
  span: Span;
  periods: Period[];
  dailyAverage: Average;
  yearBeforeDailyAverage: Average | null;
}

export interface Scopes {
  canSeeStation: boolean;
  shows: { id: string; name: string; kind: string }[];
}

export interface HistoryFilter {
  /** Vide : toute la station. */
  showId: string;
  span: Span;
  /** Vides : durée habituelle, choisie par le serveur. */
  from: string;
  to: string;
  compare: boolean;
}

/** Même seuil que le portail pour dire un relevé complet. */
const completeCoverage = 0.9;

export const isPartial = (figures: Figures) =>
  figures.audience !== null && (figures.coverage ?? 0) < completeCoverage;

/** Portée de départ : celle demandée si elle est permise, sinon la station, sinon la première émission. */
export function startScope(scopes: Scopes, wanted: string): string | null {
  if (scopes.shows.some((show) => show.id === wanted)) return wanted;
  return scopes.canSeeStation ? '' : (scopes.shows[0]?.id ?? null);
}

/** Une émission hebdomadaire vue par jour ne montrerait presque que des trous. */
export const startSpan = (wanted: string, showId: string): Span =>
  spans.find((span) => span === wanted) ?? (showId ? 'week' : 'day');

export function historyQuery(filter: HistoryFilter): string {
  const { compare, ...values } = filter;
  const query = new URLSearchParams(Object.entries(values).filter(([, value]) => value !== ''));
  if (compare) query.set('compare', 'true');
  return query.toString();
}

/** Répartition d'une seule période : les auditeurs uniques de deux périodes ne s'additionnent pas. */
export const breakdownQuery = (
  showId: string,
  span: Span,
  startsOn: string,
  breakdown: Dimension
) =>
  new URLSearchParams({
    ...(showId ? { showId } : {}),
    span,
    from: startsOn,
    to: startsOn,
    breakdown
  }).toString();

export const historyScopes = () => request<Scopes>('GET', '/api/statistics/history/scopes');

export const history = (query: string) =>
  request<History>('GET', `/api/statistics/history?${query}`);

export const csvPath = (query: string) => `/api/statistics/history/csv?${query}`;

export function measure(counts: Counts | null | undefined, metric: Metric): number | null {
  if (!counts) return null;
  return metric === 'hours' ? counts.listenSeconds / 3600 : counts[metric];
}

/** Suites de rangs relevés : un tracé par suite, donc aucune ligne ne traverse un trou. */
export function runs(values: (number | null)[]): number[][] {
  const found: number[][] = [];
  values.forEach((value, index) => {
    if (value === null) return;
    if (index > 0 && values[index - 1] !== null) found.at(-1)!.push(index);
    else found.push([index]);
  });
  return found;
}

export interface Gap {
  first: number;
  last: number;
  startsOn: string;
  endsOn: string;
  cause: Cause;
}

/** Trous, réunis quand ils se suivent pour la même raison. */
export function gaps(list: (Figures | null)[]): Gap[] {
  const found: Gap[] = [];
  list.forEach((figures, index) => {
    if (!figures || figures.audience) return;
    const cause = figures.cause ?? 'no_record';
    const previous = found.at(-1);
    if (previous && previous.last === index - 1 && previous.cause === cause) {
      previous.last = index;
      previous.endsOn = figures.endsOn;
    } else {
      found.push({
        first: index,
        last: index,
        startsOn: figures.startsOn,
        endsOn: figures.endsOn,
        cause
      });
    }
  });
  return found;
}

/** Dernière période relevée ; à défaut, la dernière. */
export function startPeriod(periods: Period[]): number {
  const index = periods.findLastIndex((period) => period.figures.audience !== null);
  return index < 0 ? periods.length - 1 : index;
}

/** Graduations rondes depuis zéro, la dernière au-dessus du maximum. Pas de demi-auditeur. */
export function ticks(maximum: number, metric: Metric): number[] {
  const rough = maximum / 4;
  const power = rough > 0 ? 10 ** Math.floor(Math.log10(rough)) : 1;
  const nice = [1, 2, 5, 10].map((step) => step * power).find((step) => step >= rough) ?? power;
  const step = metric === 'hours' ? nice : Math.max(1, nice);
  const count = Math.max(1, Math.ceil(maximum / step - 1e-9));
  return Array.from({ length: count + 1 }, (_, index) => Number((index * step).toPrecision(12)));
}

/** Touche du clavier vers la période à choisir ; nul : touche sans effet. */
export function moveTo(key: string, index: number, count: number): number | null {
  const target = {
    ArrowLeft: index - 1,
    ArrowDown: index - 1,
    ArrowRight: index + 1,
    ArrowUp: index + 1,
    Home: 0,
    End: count - 1
  }[key];
  return target === undefined ? null : Math.min(Math.max(target, 0), count - 1);
}

/** Midi UTC, lu en UTC : le fuseau du navigateur ne déplace pas le jour. */
const formatDay = (date: string, options: Intl.DateTimeFormatOptions) =>
  new Intl.DateTimeFormat('fr-FR', { ...options, timeZone: 'UTC' }).format(
    new Date(`${date}T12:00:00Z`)
  );

const numeric = (date: string) =>
  formatDay(date, { day: '2-digit', month: '2-digit', year: 'numeric' });

/** Remplace les `{noms}` d'un texte traduit. */
export const fill = (key: MessageKey, values: Record<string, string>) =>
  t(key).replace(/\{(\w+)\}/g, (whole, name: string) => values[name] ?? whole);

export const rangeLabel = (startsOn: string, endsOn: string) =>
  startsOn === endsOn
    ? numeric(startsOn)
    : fill('history.range', { from: numeric(startsOn), to: numeric(endsOn) });

export function periodLabel(span: Span, { startsOn, endsOn }: Figures): string {
  if (span === 'month') return formatDay(startsOn, { month: 'long', year: 'numeric' });
  if (span === 'week') return rangeLabel(startsOn, endsOn);
  return formatDay(startsOn, { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
}

export const axisLabel = (span: Span, startsOn: string) =>
  span === 'month'
    ? formatDay(startsOn, { month: 'short', year: '2-digit' })
    : formatDay(startsOn, { day: '2-digit', month: '2-digit', year: '2-digit' });

/** Arrondi vers le bas : 99,6 % n'est pas « tout ». */
export const percent = (share: number | null) =>
  share === null ? null : `${Math.floor(share * 100 + 1e-9)} %`;

export function countryName(code: string | null): string {
  if (!code) return t('history.unknown');
  try {
    return new Intl.DisplayNames(['fr'], { type: 'region' }).of(code) ?? code;
  } catch {
    // Pas un code de pays : montré tel que reçu.
    return code;
  }
}

/** Nom d'une ligne, et de quoi distinguer deux villes homonymes. */
export function lineLabel(dimension: Dimension, line: Line): { name: string; detail: string } {
  if (dimension === 'country') return { name: countryName(line.value), detail: '' };
  let name = line.value || t('history.unknown');
  if (dimension === 'device' && ['mobile', 'desktop', 'player'].includes(line.value)) {
    name = t(`history.device_${line.value}` as MessageKey);
  }
  const place =
    dimension === 'city'
      ? [line.region, line.country && countryName(line.country)]
      : dimension === 'region'
        ? [line.country && countryName(line.country)]
        : [];
  return { name, detail: place.filter(Boolean).join(', ') };
}
