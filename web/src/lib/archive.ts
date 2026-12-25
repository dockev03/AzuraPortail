import type { ArchiveDay } from '#lib/api.ts';

/** Période en millisecondes depuis 1970. Fin exclue. */
export interface Span {
  start: number;
  end: number;
}

export const HOUR = 3_600_000;

/** Deux fichiers séparés de moins que cela se suivent (même règle que le serveur). */
const TOLERANCE = 1000;

/** Date `AAAA-MM-JJ` à la station. */
export const dateIn = (now: Date, timeZone: string | null) =>
  new Intl.DateTimeFormat('en-CA', {
    timeZone: timeZone ?? undefined,
    year: 'numeric',
    month: '2-digit',
    day: '2-digit'
  }).format(now);

/** Le jour d'avant ou d'après, sans passer par un fuseau. */
export function shiftDate(date: string, days: number): string {
  const day = new Date(`${date}T00:00:00Z`);
  day.setUTCDate(day.getUTCDate() + days);
  return day.toISOString().slice(0, 10);
}

/** Heures réelles de la journée. */
export function hoursOf(day: ArchiveDay): Span[] {
  const starts = day.hours.map(Date.parse);
  return starts.map((start, i) => ({ start, end: starts[i + 1] ?? Date.parse(day.end) }));
}

/** Décalage de la station écrit à la fin d'un instant de l'API, en millisecondes. */
function offsetOf(iso: string): number {
  const match = /([+-])(\d{2}):(\d{2})$/.exec(iso);
  if (!match) return 0;
  return (match[1] === '-' ? -1 : 1) * (Number(match[2]) * 60 + Number(match[3])) * 60_000;
}

/** « 14:05:09 » à la station, avec le décalage de l'heure qui contient cet instant. */
export function clockAt(day: ArchiveDay, instant: number): string {
  const hour = day.hours.findLast((start) => Date.parse(start) <= instant) ?? day.hours[0];
  return new Date(instant + offsetOf(hour)).toISOString().slice(11, 19);
}

/** Vrai pour la seconde des deux heures de même nom, au passage à l'heure d'hiver. */
export const isRepeated = (day: ArchiveDay, index: number) =>
  day.hours.slice(0, index).some((start) => start.slice(11, 16) === day.hours[index].slice(11, 16));

/**
 * Instant d'une heure saisie, cherché à partir de l'heure affichée : l'heure répétée d'octobre n'est donc jamais
 * ambiguë.
 */
export function instantOf(day: ArchiveDay, index: number, time: string): number | null {
  const wanted = secondsOf(time);
  if (wanted === null) return null;
  const hours = hoursOf(day);
  for (let i = index; i < hours.length; i++) {
    const after = (wanted - secondsOf(clockAt(day, hours[i].start))!) * 1000;
    if (after >= 0 && hours[i].start + after < hours[i].end) return hours[i].start + after;
  }
  return null;
}

function secondsOf(time: string): number | null {
  const match = /^(\d{2}):(\d{2})(?::(\d{2}))?$/.exec(time);
  return match ? Number(match[1]) * 3600 + Number(match[2]) * 60 + Number(match[3] ?? 0) : null;
}

/** Périodes d'un seul tenant que la personne peut écouter. */
export function playable(day: ArchiveDay): Span[] {
  const joined: Span[] = [];
  for (const file of day.files) {
    const [start, end] = [Date.parse(file.start), Date.parse(file.end)];
    const last = joined.at(-1);
    if (last && start - last.end <= TOLERANCE) last.end = Math.max(last.end, end);
    else joined.push({ start, end });
  }
  return joined.flatMap((span) =>
    day.windows
      .map((window) => clip(span, { start: Date.parse(window.start), end: Date.parse(window.end) }))
      .filter((part) => part !== null)
  );
}

/** Partie commune, ou `null`. */
export function clip(span: Span, bounds: Span): Span | null {
  const start = Math.max(span.start, bounds.start);
  const end = Math.min(span.end, bounds.end);
  return end > start ? { start, end } : null;
}

/** Place sur la frise, en pourcentage de l'heure. */
export const placeIn = (span: Span, hour: Span) => ({
  left: ((span.start - hour.start) / (hour.end - hour.start)) * 100,
  width: ((span.end - span.start) / (hour.end - hour.start)) * 100
});

/** Trous de la journée ; celui qui dure encore s'arrête à `now`. */
export const gapsOf = (day: ArchiveDay, now: number) =>
  day.gaps.map((gap) => ({
    start: Date.parse(gap.start),
    end: gap.end === null ? Math.min(now, Date.parse(day.end)) : Date.parse(gap.end),
    cause: gap.cause,
    ongoing: gap.end === null
  }));

export type ExtractError = 'invalid' | 'gap';

export function checkExtract(
  parts: Span[],
  start: number | null,
  end: number | null
): ExtractError | null {
  if (start === null || end === null || end <= start || end - start > HOUR) return 'invalid';
  return parts.some((part) => part.start <= start && end <= part.end) ? null : 'gap';
}

export function audioUrl(span: Span, download = false): string {
  const at = (instant: number) => new Date(instant).toISOString();
  return `/api/archive/audio?from=${at(span.start)}&to=${at(span.end)}${download ? '&download=true' : ''}`;
}
