import type { Replacement, Session, Weekday } from '#lib/api.ts';
import { stationTime } from '#lib/date.ts';
import { t } from '#lib/i18n/index.ts';

/** Rôles qui tiennent un planning (SECURITY.md). */
export const hasPlanning = (session: Session) =>
  !session.otpSetupRequired &&
  session.roles.some((grant) => ['host', 'station_manager', 'admin'].includes(grant.role));

/** « 17/06/2026 07:00 – 09:00 », avec la date de fin quand elle change. */
export function period(start: string, end: string): string {
  const [from, to] = [stationTime(start), stationTime(end)];
  return `${from} – ${to.startsWith(from.slice(0, 10)) ? to.slice(11) : to}`;
}

export const dayList = (days: Weekday[]) => days.map((day) => t(`schedule.${day}`)).join(', ');

/** Ce que la personne remplacée peut encore faire. */
export const isActive = (replacement: Pick<Replacement, 'status'> | null) =>
  replacement !== null && ['proposed', 'accepted', 'approved'].includes(replacement.status);

export const replacementText = (replacement: Replacement) =>
  t('planning.replacement_line')
    .replace('{show}', () => replacement.show)
    .replace('{when}', () => period(replacement.start, replacement.end))
    .replace('{absent}', () => replacement.absent)
    .replace('{substitute}', () => replacement.substitute);
