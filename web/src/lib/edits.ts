/** Découpe simple (CHR-08) : points et calculs, sans rien toucher au son. Mêmes règles que `AudioEdit` côté serveur. */

export interface Cut {
  startMs: number;
  endMs: number;
}

export interface SoundEdit extends Cut {
  cuts: Cut[];
  fadeInMs: number;
  fadeOutMs: number;
}

export const maxCuts = 50;
export const maxFadeMs = 30_000;
export const minDurationMs = 1000;
/** Crêtes de la forme d'onde fine : une toutes les 20 ms. */
export const finePeakMs = 20;
const minPieceMs = 10;

export const wholeSound = (length: number): SoundEdit => ({
  startMs: 0,
  endMs: length,
  cuts: [],
  fadeInMs: 0,
  fadeOutMs: 0
});

/** Range les points comme le serveur les attend : dans le son, dans l'ordre, sans chevauchement ni miette. */
export function tidy(edit: SoundEdit, length: number): SoundEdit {
  const within = (ms: number) => Math.min(Math.max(Math.round(ms), 0), length);
  let startMs = within(Math.min(edit.startMs, edit.endMs));
  let endMs = within(Math.max(edit.startMs, edit.endMs));
  const cuts: Cut[] = [];
  const ordered = edit.cuts
    .map((cut) => ({
      startMs: within(Math.min(cut.startMs, cut.endMs)),
      endMs: within(Math.max(cut.startMs, cut.endMs))
    }))
    .filter((cut) => cut.endMs > cut.startMs && cut.endMs > startMs && cut.startMs < endMs)
    .toSorted((a, b) => a.startMs - b.startMs);
  for (const cut of ordered) {
    const last = cuts.at(-1);
    if (last && cut.startMs - last.endMs < minPieceMs) last.endMs = Math.max(last.endMs, cut.endMs);
    else cuts.push(cut);
  }
  // Une coupe qui touche un bord n'est qu'un début ou une fin déplacés.
  while (cuts.length > 0 && cuts[0].startMs - startMs < minPieceMs) startMs = cuts.shift()!.endMs;
  while (cuts.length > 0 && endMs - cuts.at(-1)!.endMs < minPieceMs) endMs = cuts.pop()!.startMs;
  const fade = (ms: number) => Math.min(Math.max(Math.round(ms), 0), maxFadeMs);
  return {
    startMs,
    endMs: Math.max(startMs, endMs),
    cuts,
    fadeInMs: fade(edit.fadeInMs),
    fadeOutMs: fade(edit.fadeOutMs)
  };
}

export const keptMs = (edit: SoundEdit) =>
  edit.endMs - edit.startMs - edit.cuts.reduce((sum, cut) => sum + cut.endMs - cut.startMs, 0);

export type EditProblem = 'too_short' | 'too_many' | 'fades';

/** Ce qui empêche d'envoyer des points déjà rangés. */
export function problemOf(edit: SoundEdit): EditProblem | undefined {
  if (keptMs(edit) < minDurationMs) return 'too_short';
  if (edit.cuts.length > maxCuts) return 'too_many';
  if (edit.fadeInMs + edit.fadeOutMs > keptMs(edit)) return 'fades';
}

export const sameEdit = (a: SoundEdit, b: SoundEdit) => JSON.stringify(a) === JSON.stringify(b);

/** Où continuer l'écoute : après la coupe s'il y en a une ici, `undefined` une fois la fin passée. */
export function playableAt(edit: SoundEdit, ms: number): number | undefined {
  if (ms >= edit.endMs) return undefined;
  if (ms < edit.startMs) return edit.startMs;
  const cut = edit.cuts.find((c) => ms >= c.startMs && ms < c.endMs);
  return cut ? cut.endMs : ms;
}

/** Volume des fondus, de 0 à 1, à cet endroit de l'original. */
export function fadeAt(edit: SoundEdit, ms: number): number {
  const removed = edit.cuts.reduce(
    (sum, cut) => sum + Math.max(0, Math.min(ms, cut.endMs) - cut.startMs),
    0
  );
  const at = ms - edit.startMs - removed;
  const up = edit.fadeInMs ? at / edit.fadeInMs : 1;
  const down = edit.fadeOutMs ? (keptMs(edit) - at) / edit.fadeOutMs : 1;
  return Math.min(Math.max(Math.min(up, down), 0), 1);
}

/** Annuler et rétablir. Immuable : chaque changement rend un nouvel historique. */
export interface History {
  past: SoundEdit[];
  now: SoundEdit;
  future: SoundEdit[];
}

export const startHistory = (now: SoundEdit): History => ({ past: [], now, future: [] });

export const change = (history: History, next: SoundEdit): History =>
  sameEdit(history.now, next)
    ? history
    : { past: [...history.past, history.now].slice(-100), now: next, future: [] };

export const undo = ({ past, now, future }: History): History =>
  past.length === 0
    ? { past, now, future }
    : { past: past.slice(0, -1), now: past.at(-1)!, future: [now, ...future] };

export const redo = ({ past, now, future }: History): History =>
  future.length === 0
    ? { past, now, future }
    : { past: [...past, now], now: future[0], future: future.slice(1) };

/** Partie visible de la forme d'onde. */
export interface View {
  fromMs: number;
  spanMs: number;
}

const minSpanMs = 2000;

/** Zoome de `factor` (2 : deux fois plus près) en gardant `aroundMs` en vue. */
export function zoom(view: View, factor: number, aroundMs: number, length: number): View {
  const spanMs = Math.min(Math.max(view.spanMs / factor, Math.min(minSpanMs, length)), length);
  const ratio = Math.min(Math.max((aroundMs - view.fromMs) / view.spanMs, 0), 1);
  return scroll({ fromMs: aroundMs - ratio * spanMs, spanMs }, length);
}

export const scroll = (view: View, length: number): View => ({
  ...view,
  fromMs: Math.min(Math.max(view.fromMs, 0), length - view.spanMs)
});

/** Crêtes de la partie visible, de 0 à 1, sur `count` barres. `peakMs` : durée d'une crête. */
export function visiblePeaks(
  peaks: Uint8Array,
  peakMs: number,
  view: View,
  count: number
): number[] {
  return Array.from({ length: count }, (_, i) => {
    const from = Math.floor((view.fromMs + (i * view.spanMs) / count) / peakMs);
    const to = Math.max(
      Math.ceil((view.fromMs + ((i + 1) * view.spanMs) / count) / peakMs),
      from + 1
    );
    let max = 0;
    for (let j = from; j < to && j < peaks.length; j++) max = Math.max(max, peaks[j]);
    return max / 255;
  });
}

/** « 3:07,25 » ou « 1:02:03,00 ». */
export function preciseTime(ms: number): string {
  const hundredths = Math.round(ms / 10);
  const seconds = Math.floor(hundredths / 100);
  const two = (value: number) => String(value).padStart(2, '0');
  const end = `${two(seconds % 60)},${two(hundredths % 100)}`;
  const minutes = Math.floor(seconds / 60);
  return minutes >= 60
    ? `${Math.floor(minutes / 60)}:${two(minutes % 60)}:${end}`
    : `${minutes}:${end}`;
}

/** Lit « 1:02:03,5 », « 3:07.25 » ou « 12 ». `undefined` si ce n'est pas une durée. */
export function parseTime(text: string): number | undefined {
  const match = /^(?:(?:(\d+):)?(\d{1,3}):)?(\d+(?:[.,]\d{1,3})?)$/.exec(text.trim());
  if (!match) return undefined;
  const [, hours = '0', minutes = '0', seconds] = match;
  return Math.round(
    (Number(hours) * 3600 + Number(minutes) * 60 + Number(seconds.replace(',', '.'))) * 1000
  );
}
