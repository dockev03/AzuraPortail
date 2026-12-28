import type { AiringDay, ScheduleContent, ScheduleKind, ScheduleSlot } from '#lib/api.ts';
import type { Period } from '#lib/history.ts';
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

/** Sur des dates sans heure, comptées en UTC : un changement d'heure ne les déplace pas. */
export const addDays = (date: string, days: number) =>
  new Date(Date.parse(`${date}T00:00:00Z`) + days * 86_400_000).toISOString().slice(0, 10);

/** Les 14 jours finis à la station : la semaine montrée et celle d'avant. */
export function audienceRange(now: Date, timeZone: string | null) {
  const today = stationDate(now, timeZone);
  return { from: addDays(today, -14), to: addDays(today, -1) };
}

/**
 * Les 7 derniers jours, chacun face au même jour de la semaine précédente. Ce repère prend la place
 * de « l'année d'avant » de la courbe d'historique.
 */
export const againstWeekBefore = (periods: Period[]): Period[] =>
  periods.slice(-7).map(({ figures }) => {
    const startsOn = addDays(figures.startsOn, -7);
    return {
      figures,
      yearBefore: periods.find((period) => period.figures.startsOn === startsOn)?.figures ?? null,
      delta: null,
      breakdown: null
    };
  });

/** Passages programmés : les trois états ne se recoupent pas. */
export const airingTotal = (day: Omit<AiringDay, 'date'>) => day.aired + day.planned + day.missed;

export const sumAirings = (days: AiringDay[]) =>
  days.reduce(
    (sum, day) => ({
      aired: sum.aired + day.aired,
      planned: sum.planned + day.planned,
      missed: sum.missed + day.missed
    }),
    { aired: 0, planned: 0, missed: 0 }
  );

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
  piecesOf([...slotsOn(content, addDays(date, -1)), ...slotsOn(content, date)], weekdayOf(date));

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
