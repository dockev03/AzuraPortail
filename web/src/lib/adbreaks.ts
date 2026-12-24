import type { AdBreak, AdBreakSheet, Jingle } from '#lib/api.ts';
import { WEEK } from '#lib/schedule.ts';

export const screenOf = (screen?: AdBreak, jingleId = ''): AdBreakSheet => ({
  name: screen?.name ?? '',
  days: screen ? [...screen.days] : WEEK.slice(0, 5),
  time: screen?.time.slice(0, 5) ?? '08:00',
  mode: screen?.mode ?? 'soft',
  toleranceMinutes: screen?.toleranceMinutes ?? 5,
  maxSeconds: screen?.maxSeconds ?? 120,
  openingJingleId: screen?.openingJingleId ?? jingleId,
  closingJingleId: screen?.closingJingleId ?? jingleId,
  isActive: screen?.isActive ?? true
});

/** Le serveur reste seul juge : ceci évite seulement un envoi voué au refus. */
export const isValidScreen = (sheet: AdBreakSheet) =>
  sheet.name.trim() !== '' &&
  sheet.days.length > 0 &&
  sheet.time !== '' &&
  sheet.openingJingleId !== '' &&
  sheet.closingJingleId !== '' &&
  sheet.maxSeconds >= 10 &&
  sheet.maxSeconds <= 1800 &&
  sheet.toleranceMinutes >= (sheet.mode === 'strict' ? 1 : 0) &&
  sheet.toleranceMinutes <= 60;

export const usableJingles = (jingles: Jingle[]) =>
  jingles.filter((jingle) => jingle.status === 'ready');
