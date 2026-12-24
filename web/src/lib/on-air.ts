import type { MessageKey } from '#lib/i18n/index.ts';

/** Au-delà, une donnée est montrée comme ancienne, jamais comme actuelle (GRI-03). */
export const STALE_AFTER = 60;

/** La collecte des passages ouvre un trou après 5 minutes sans réponse. */
export const COLLECTION_STALE_AFTER = 300;

/**
 * Âge actuel d'une donnée : celui donné par le serveur, plus le temps passé depuis la réponse. L'heure du
 * navigateur ne sert qu'à mesurer cette durée.
 */
export const ageNow = (
  ageSeconds: number | null,
  receivedAt: number,
  now: number
): number | null =>
  ageSeconds === null ? null : ageSeconds + Math.max(0, Math.floor((now - receivedAt) / 1000));

export const isStale = (age: number | null, limit = STALE_AFTER) => age === null || age > limit;

export function ageText(age: number | null, t: (key: MessageKey) => string): string {
  if (age === null) return t('on_air.never');
  const [key, value]: [MessageKey, number] =
    age < 120
      ? ['on_air.seconds_ago', age]
      : age < 7200
        ? ['on_air.minutes_ago', Math.floor(age / 60)]
        : ['on_air.hours_ago', Math.floor(age / 3600)];
  return t(key).replace('{n}', String(value));
}

/** « 14:05 » depuis un instant déjà exprimé en heure de la station. */
export const stationTime = (instant: string) => instant.slice(11, 16);
