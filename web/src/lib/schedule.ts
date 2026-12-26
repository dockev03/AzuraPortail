import type {
  ScheduleBlock,
  ScheduleContent,
  ScheduleException,
  ScheduleIssue,
  ScheduleSlot,
  Weekday
} from '#lib/api.ts';
import { t } from '#lib/i18n/index.ts';

export const WEEK: Weekday[] = [
  'monday',
  'tuesday',
  'wednesday',
  'thursday',
  'friday',
  'saturday',
  'sunday'
];

export const STEP = 5;
export const DAY = 24 * 60;

/** Pas du glisser-déposer. Le formulaire et Maj + flèches vont à 5 minutes. */
export const DRAG_STEP = 15;

type Names = Record<string, string>;

/** « 07:30:00 » ou « 07:30 » en minutes depuis minuit. */
export function minutes(time: string): number {
  const [hours, rest] = time.split(':');
  return Number(hours) * 60 + Number(rest);
}

/** Minutes en « 07:30 ». Au-delà de minuit, l'heure du lendemain. */
export function clock(value: number): string {
  const minute = ((value % DAY) + DAY) % DAY;
  return `${String(Math.floor(minute / 60)).padStart(2, '0')}:${String(minute % 60).padStart(2, '0')}`;
}

export const endOf = (block: Pick<ScheduleBlock, 'time' | 'durationMinutes'>) =>
  clock(minutes(block.time) + block.durationMinutes);

/** Une fin avant le début tombe le lendemain ; la même heure donne 24 h. */
export function durationBetween(start: string, end: string): number {
  const duration = minutes(end) - minutes(start);
  return duration > 0 ? duration : duration + DAY;
}

export const isOnStep = (time: string) => time !== '' && minutes(time) % STEP === 0;

/** Partie d'un créneau dans une colonne : un créneau qui passe minuit en a deux. */
export interface Piece {
  slot: ScheduleSlot;
  start: number;
  end: number;
  /** Suite du créneau de la veille. */
  continued: boolean;
}

export function piecesOf(slots: ScheduleSlot[], day: Weekday): Piece[] {
  const previous = WEEK[(WEEK.indexOf(day) + 6) % 7];
  return slots
    .flatMap((slot): Piece[] => {
      const start = minutes(slot.time);
      const end = start + slot.durationMinutes;
      if (slot.day === day) return [{ slot, start, end: Math.min(end, DAY), continued: false }];
      if (slot.day === previous && end > DAY) {
        return [{ slot, start: 0, end: end - DAY, continued: true }];
      }
      return [];
    })
    .sort((a, b) => a.start - b.start);
}

/** Déplace de tant de jours et de minutes. La semaine se referme : dimanche soir mène à lundi. */
export function moved(slot: ScheduleSlot, days: number, delta: number): ScheduleSlot {
  const week = 7 * DAY;
  const start = (WEEK.indexOf(slot.day) + days) * DAY + minutes(slot.time) + delta;
  const minute = ((start % week) + week) % week;
  return { ...slot, day: WEEK[Math.floor(minute / DAY)], time: clock(minute) };
}

export const resized = (slot: ScheduleSlot, delta: number): ScheduleSlot => ({
  ...slot,
  durationMinutes: Math.min(Math.max(slot.durationMinutes + delta, STEP), DAY)
});

export const snap = (value: number, step = DRAG_STEP) => Math.round(value / step) * step;

export const replaceSlot = (slots: ScheduleSlot[], slot: ScheduleSlot) =>
  slots.some((s) => s.key === slot.key)
    ? slots.map((s) => (s.key === slot.key ? slot : s))
    : [...slots, slot];

/** Les jours visés sont remplacés. Les copies sont de nouveaux créneaux. */
export function copyDay(
  slots: ScheduleSlot[],
  from: Weekday,
  to: Weekday[],
  newKey: () => string
): ScheduleSlot[] {
  const targets = to.filter((day) => day !== from);
  const source = slots.filter((slot) => slot.day === from);
  return [
    ...slots.filter((slot) => !targets.includes(slot.day)),
    ...targets.flatMap((day) => source.map((slot) => ({ ...slot, key: newKey(), day })))
  ];
}

/** Jour de semaine d'une date « 2026-06-12 », sans fuseau. */
export const weekdayOf = (date: string): Weekday =>
  WEEK[(new Date(`${date}T00:00:00Z`).getUTCDay() + 6) % 7];

export const conflictKeys = (issues: ScheduleIssue[]) =>
  new Set(issues.filter((issue) => issue.type === 'overlap').flatMap((issue) => issue.keys));

/** Seul un trou se confirme ; le reste, sauf l'avertissement d'heure d'été, bloque. */
export const isBlocking = (issue: ScheduleIssue) =>
  issue.type !== 'gap' && issue.type !== 'skipped';

/** Nom affiché : l'émission, sinon le type. */
export const blockName = (
  block: { kind: ScheduleBlock['kind'] | null; showId: string | null; clockId?: string | null },
  names: Names
) => {
  if (block.showId) return names[block.showId] ?? '?';
  const kind = t(`schedule.kind_${block.kind ?? 'music'}`);
  // Sans droit sur la grille, le nom de l'heure type n'est pas connu.
  const clock = block.clockId ? names[block.clockId] : undefined;
  return clock ? `${kind} (${clock})` : kind;
};

export const describeBlock = (
  block: Pick<ScheduleBlock, 'time' | 'durationMinutes' | 'kind' | 'showId' | 'clockId'>,
  names: Names
) => `${block.time.slice(0, 5)}-${endOf(block)} ${blockName(block, names)}`;

export const describeSlot = (slot: ScheduleSlot, names: Names) =>
  `${t(`schedule.${slot.day}`)} ${describeBlock(slot, names)}`;

const isBlock = (e: ScheduleException): e is ScheduleException & ScheduleBlock =>
  e.time !== null && e.durationMinutes !== null && e.kind !== null;

/** Sans la date, affichée à côté. */
export function describeException(
  exception: ScheduleException,
  slots: ScheduleSlot[],
  names: Names
): string {
  const target = slots.find((slot) => slot.key === exception.slotKey);
  const before = target ? describeBlock(target, names) : t('schedule.target_lost');
  const after = isBlock(exception) ? describeBlock(exception, names) : '';
  const text =
    exception.action === 'add'
      ? t('schedule.exception_added')
      : exception.action === 'replace'
        ? t('schedule.exception_replaced')
        : t('schedule.exception_cancelled');
  return text.replace('{before}', () => before).replace('{after}', () => after);
}

/** « ven. 12/06/2026 ». */
export const shortDate = (date: string) =>
  new Intl.DateTimeFormat('fr-FR', {
    weekday: 'short',
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    timeZone: 'UTC'
  }).format(new Date(`${date}T00:00:00Z`));

/** Une date précise, sinon chaque semaine. */
export const whenText = (at: { day: Weekday | null; date: string | null; time: string }) =>
  t('schedule.at')
    .replace('{day}', () =>
      at.date ? shortDate(at.date) : t(`schedule.${at.day ?? 'monday'}`).toLowerCase()
    )
    .replace('{time}', () => at.time.slice(0, 5));

export function durationText(value: number): string {
  const [hours, rest] = [Math.floor(value / 60), value % 60];
  const parts = [
    hours > 0 ? t('schedule.hours').replace('{n}', () => String(hours)) : '',
    rest > 0 ? t('schedule.minutes').replace('{n}', () => String(rest)) : ''
  ];
  return parts.filter(Boolean).join(' ');
}

export function describeIssue(
  issue: ScheduleIssue,
  content: ScheduleContent,
  names: Names
): string {
  const involved = [...content.slots, ...content.exceptions]
    .filter((item) => issue.keys.includes(item.key))
    .map((item) => blockName(item, names));
  return t(`schedule.issue_${issue.type}`)
    .replace('{when}', () => whenText(issue))
    .replace('{names}', () => involved.join(', '))
    .replace('{duration}', () => durationText(issue.durationMinutes));
}
