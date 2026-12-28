import type { ScheduleContent, ScheduleKind, ScheduleSlot } from '#lib/api.ts';
import { DAY, piecesOf, WEEK, weekdayOf } from '#lib/schedule.ts';

export const KINDS: ScheduleKind[] = ['live', 'recorded', 'music'];

/** La date « 2026-06-12 » à l'heure de la station. */
export const stationDate = (now: Date, timeZone: string | null) =>
  new Intl.DateTimeFormat('en-CA', {
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    timeZone: timeZone ?? undefined
  }).format(now);

const dayBefore = (date: string) =>
  new Date(Date.parse(`${date}T00:00:00Z`) - 86_400_000).toISOString().slice(0, 10);

/** Les créneaux qui commencent à cette date, exceptions appliquées. */
function slotsOn(content: ScheduleContent, date: string): ScheduleSlot[] {
  const day = weekdayOf(date);
  const exceptions = content.exceptions.filter((exception) => exception.date === date);
  const dropped = new Set(exceptions.map((exception) => exception.slotKey));
  const added = exceptions.flatMap((exception): ScheduleSlot[] => {
    const { action, key, time, durationMinutes, kind, showId, clockId } = exception;
    if (action === 'cancel' || time === null || durationMinutes === null || kind === null)
      return [];
    return [{ key, day, time, durationMinutes, kind, showId, clockId }];
  });
  return [...content.slots.filter((slot) => slot.day === day && !dropped.has(slot.key)), ...added];
}

/** Le programme d'une date, y compris ce qui déborde de la veille. Minutes depuis minuit. */
export const programmeOf = (content: ScheduleContent, date: string) =>
  piecesOf([...slotsOn(content, dayBefore(date)), ...slotsOn(content, date)], weekdayOf(date));

/** Minutes par type, jour par jour, sur la semaine type. */
export const weekByDay = (content: ScheduleContent) =>
  WEEK.map((day) => {
    const minutes: Record<ScheduleKind, number> = { live: 0, recorded: 0, music: 0 };
    for (const piece of piecesOf(content.slots, day)) {
      minutes[piece.slot.kind] += piece.end - piece.start;
    }
    return { day, minutes };
  });

export interface Share {
  kind: ScheduleKind | 'free';
  minutes: number;
  percent: number;
  /** Début sur l'anneau, de 0 à 100. */
  offset: number;
}

/** La semaine type répartie par type ; « free » : ce que la grille ne couvre pas. */
export function weekShares(content: ScheduleContent): Share[] {
  const days = weekByDay(content);
  const total = 7 * DAY;
  const used = KINDS.map((kind) => ({
    kind,
    minutes: days.reduce((sum, day) => sum + day.minutes[kind], 0)
  }));
  const free = Math.max(0, total - used.reduce((sum, share) => sum + share.minutes, 0));
  let offset = 0;
  return [...used, { kind: 'free' as const, minutes: free }].map((share) => {
    const percent = (share.minutes / total) * 100;
    const placed = { ...share, percent, offset };
    offset += percent;
    return placed;
  });
}
