import type {
  VoiceMix,
  VoiceTrack,
  VoiceTrackCheck,
  VoiceTrackPlacement,
  Weekday
} from '#lib/api.ts';
import type { MessageKey } from '#lib/i18n/index.ts';
import type { Track } from '#lib/library.ts';

export interface Song {
  id: string;
  label: string;
}

/** Saisie en cours. `chain` : la voix passe entre deux titres choisis (VT-03). */
export interface VoiceTrackForm {
  soundId: string;
  date: string;
  time: string;
  validTo: string;
  repeat: boolean;
  days: Weekday[];
  chain: boolean;
  previous: Song | null;
  next: Song | null;
  /** Absent : repères des titres en cours de lecture. */
  mix?: VoiceMix | null;
}

export const songOf = (track: Pick<Track, 'id' | 'artist' | 'title' | 'path'>): Song => ({
  id: track.id,
  label: [track.artist, track.title || track.path].filter(Boolean).join(' - ')
});

/** Un enchaînement n’a qu’une date : la répétition cochée avant ne compte plus. */
export function placementOf(form: VoiceTrackForm): VoiceTrackPlacement {
  const repeat = form.repeat && !form.chain;
  return {
    soundId: form.soundId,
    date: form.date,
    time: form.time ? `${form.time}:00` : '',
    validTo: repeat ? form.validTo : form.date,
    days: repeat ? form.days : [],
    previousTrackId: form.chain ? (form.previous?.id ?? null) : null,
    nextTrackId: form.chain ? (form.next?.id ?? null) : null,
    mix: form.chain ? (form.mix ?? null) : null
  };
}

/** Ce qui empêche d’enregistrer, à dire à l’écran. Nul : la saisie est complète. */
export function blocker(form: VoiceTrackForm): MessageKey | null {
  if (!form.soundId) return 'voice_track.need_sound';
  if (!form.chain) return form.repeat && !form.days.length ? 'voice_track.need_day' : null;
  if (!form.previous || !form.next) return 'voice_track.need_songs';
  if (form.previous.id === form.next.id) return 'voice_track.same_song';
  return form.mix === undefined ? 'voice_mix.loading' : null;
}

/** À confirmer avant d’enregistrer, sans bloquer. */
export function warningsOf(check: VoiceTrackCheck): MessageKey[] {
  const warnings: MessageKey[] = [];
  if (check.scheduledLive) warnings.push('voice_track.live_warning');
  if (check.delaysAds) warnings.push('voice_track.ads_warning');
  return warnings;
}

/** État affiché : la preuve d’un passage, sinon le refus du prochain. */
export function stateOf(
  item: Pick<VoiceTrack, 'cancelledAt' | 'lastOutcome' | 'issue'>
): MessageKey | null {
  if (item.cancelledAt) return 'voice_track.cancelled';
  if (item.issue === 'unknown_media') return 'voice_track.issue_unknown_media';
  if (item.issue) return 'voice_track.issue_plugin';
  switch (item.lastOutcome) {
    case 'aired':
    case 'partial':
    case 'missed':
      return `segments.state_${item.lastOutcome}`;
    default:
      return null;
  }
}
