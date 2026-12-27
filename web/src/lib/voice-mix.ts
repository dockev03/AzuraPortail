import type { SoundVersion, VoiceMix } from '#lib/api.ts';
import { hasAirPoint, type CueSheet } from '#lib/cues.ts';

/** Calage d'une voix entre deux titres (VT-04). Mêmes bornes que `VoiceMix` côté serveur. */

export const minDuckDb = -24;
export const defaultDuckDb = -12;

/** La musique baisse avant la voix et remonte après elle. */
export const duckRampMs = 500;

/** Ce qu'on entend des titres, avant la voix et après le départ du suivant. */
export const contextMs = 10_000;

/** Au-delà, le navigateur garderait trop de son en mémoire. */
export const maxHeardMs = 10 * 60_000;

/** Partie jouée d'un son, en millisecondes de son fichier. */
export interface Part {
  startMs: number;
  endMs: number;
  gainDb: number;
}

export interface ChainSong extends Part {
  /** Fin de la partie chantée. Nul : pas saisie. */
  outroStartMs: number | null;
  introEndMs: number | null;
}

export interface Chain {
  previous: ChainSong;
  voice: Part;
  next: ChainSong;
}

const played = (part: Part) => part.endMs - part.startMs;
const clamp = (value: number, max: number) => Math.min(Math.max(Math.round(value), 0), max);

/** Points hors du fichier ou en désordre : ignorés, comme à l'antenne. */
export function songPart(sheet: CueSheet): ChainSong {
  const { points, lengthMs } = sheet;
  let startMs = points.cueInMs !== null && points.cueInMs <= lengthMs ? points.cueInMs : 0;
  let endMs = points.cueOutMs !== null && points.cueOutMs <= lengthMs ? points.cueOutMs : lengthMs;
  if (endMs < startMs) [startMs, endMs] = [0, lengthMs];
  // Un repère posé coupe AutoCue pour ce titre, gain compris.
  const automatic = sheet.autoCue === true && !hasAirPoint(points);
  return {
    startMs,
    endMs,
    gainDb: sheet.amplifyDb ?? (automatic ? (sheet.gainDb ?? 0) : 0),
    outroStartMs: points.outroStartMs,
    introEndMs: points.introEndMs
  };
}

/** Gain que le plugin pose sous AutoCue sur les sons du portail (ADR-25). */
const autoCueVoiceDb = 2;

export const voicePart = (version: Pick<SoundVersion, 'durationMs'>, autoCue: boolean): Part => ({
  startMs: 0,
  endMs: version.durationMs ?? 0,
  gainDb: autoCue ? autoCueVoiceDb : 0
});

/** Durée de la fin sans chant. Sans repère : zéro, donc aucune superposition. */
export const outroMs = ({ previous }: Chain) =>
  previous.outroStartMs === null
    ? 0
    : clamp(previous.endMs - previous.outroStartMs, played(previous));

export const introMs = ({ next }: Chain) =>
  next.introEndMs === null ? 0 : clamp(next.introEndMs - next.startMs, played(next));

/**
 * @param voiceLeadMs Avance choisie. Nulle : la voix commence à la fin de la partie chantée.
 * L'intro du titre suivant finit avec la voix, sans jamais chevaucher le titre précédent.
 */
export function mixOf(chain: Chain, voiceLeadMs: number | null, musicDuckDb: number): VoiceMix {
  const lead = clamp(voiceLeadMs ?? outroMs(chain), played(chain.previous));
  return {
    voiceLeadMs: lead,
    nextLeadMs: Math.min(introMs(chain), Math.max(played(chain.voice) - lead, 0)),
    musicDuckDb
  };
}

/** La voix commence avant la fin de la partie chantée, ou sans qu'on sache où elle finit. */
export const coversSinging = (chain: Chain, mix: VoiceMix) => mix.voiceLeadMs > outroMs(chain);

export type ClipKey = 'previous' | 'voice' | 'next';

export interface Clip {
  key: ClipKey;
  /** Départ, depuis le début de l'écoute. */
  atMs: number;
  /** Partie du fichier. */
  fromMs: number;
  toMs: number;
  gainDb: number;
}

export interface Listening {
  clips: Clip[];
  lengthMs: number;
  voiceStartMs: number;
  voiceEndMs: number;
  duckDb: number;
}

/** @param mix Nul : les trois sons à la suite, comme à l'antenne aujourd'hui. */
export function listeningOf(chain: Chain, mix: VoiceMix | null): Listening {
  const { previous, voice, next } = chain;
  // Depuis l'entrée du premier titre.
  const previousEnd = played(previous);
  const voiceStart = previousEnd - (mix?.voiceLeadMs ?? 0);
  const voiceEnd = voiceStart + played(voice);
  const nextStart = Math.max(previousEnd, voiceEnd - (mix?.nextLeadMs ?? 0));
  const from = Math.max(voiceStart - contextMs, 0);
  const to = Math.min(Math.max(voiceEnd, nextStart) + contextMs, nextStart + played(next));
  return {
    clips: [
      {
        key: 'previous',
        atMs: 0,
        fromMs: previous.startMs + from,
        toMs: previous.endMs,
        gainDb: previous.gainDb
      },
      {
        key: 'voice',
        atMs: voiceStart - from,
        fromMs: voice.startMs,
        toMs: voice.endMs,
        gainDb: voice.gainDb
      },
      {
        key: 'next',
        atMs: nextStart - from,
        fromMs: next.startMs,
        toMs: next.startMs + Math.max(to - nextStart, 0),
        gainDb: next.gainDb
      }
    ],
    lengthMs: Math.max(to, voiceEnd) - from,
    voiceStartMs: voiceStart - from,
    voiceEndMs: voiceEnd - from,
    duckDb: mix?.musicDuckDb ?? 0
  };
}

/** Baisse de la musique à cet instant de l'écoute, en décibels. */
export function duckAt(
  { voiceStartMs, voiceEndMs, duckDb }: Pick<Listening, 'voiceStartMs' | 'voiceEndMs' | 'duckDb'>,
  ms: number
): number {
  const away = Math.max(voiceStartMs - ms, ms - voiceEndMs, 0);
  return away >= duckRampMs ? 0 : duckDb * (1 - away / duckRampMs);
}

export const amplitude = (decibels: number) => 10 ** (decibels / 20);
