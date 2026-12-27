import type { EncoderStatus, SupervisedComponent } from '#lib/api.ts';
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

/** La supervision contrôle toutes les 30 s ; au-delà de 5 min elle est arrêtée. */
export const WATCH_STALE_AFTER = 300;

/** AzuraCast et le plugin ont déjà leur ligne, plus fraîche. */
export const watchedRows = (components: SupervisedComponent[]) =>
  components.filter(
    (
      c
    ): c is SupervisedComponent & {
      component: 'disk' | 'antenna_live' | 'encoder' | 'audience';
    } => c.component !== 'azuracast' && c.component !== 'plugin'
  );

/**
 * Vert, à regarder, ou neutre : un studio éteint ou un encodeur qui ne diffuse pas, hors direct, n'est pas
 * une panne.
 */
export function componentTone(row: SupervisedComponent, live: boolean | null): 'ok' | 'wait' | '' {
  if (row.status === 'ok') return 'ok';
  const studio = row.component === 'antenna_live' || row.component === 'encoder';
  return !studio || live || row.alerted ? 'wait' : '';
}

/** Ce que dit l'encodeur, du plus important au détail. Un encodeur muet n'annonce plus rien. */
export function encoderFlags(encoder: EncoderStatus): MessageKey[] {
  if (!encoder.online) return ['on_air.encoder_offline'];
  const flags: MessageKey[] = [
    encoder.streaming ? 'on_air.encoder_streaming' : 'on_air.encoder_stopped',
    encoder.recording ? 'on_air.encoder_recording' : 'on_air.encoder_not_recording'
  ];
  if (encoder.silence) flags.push('on_air.encoder_silence');
  if (encoder.clipping) flags.push('on_air.encoder_clipping');
  if (encoder.standby) flags.push('on_air.encoder_standby');
  return flags;
}

/** « 14:05 » depuis un instant déjà exprimé en heure de la station. */
export const stationTime = (instant: string) => instant.slice(11, 16);
