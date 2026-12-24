import type { RundownContent, RundownLine } from '#lib/api.ts';

/** « 90 », « 1:30 » ou « 1:02:03 » en secondes. Nul : saisie illisible. */
export function parseDuration(text: string): number | null {
  const trimmed = text.trim();
  if (trimmed === '') return 0;
  if (!/^\d{1,5}(:[0-5]\d){0,2}$/.test(trimmed)) return null;
  return trimmed.split(':').reduce((total, part) => total * 60 + Number(part), 0);
}

export function formatDuration(seconds: number): string {
  const value = Math.abs(Math.round(seconds));
  const [hours, minutes, rest] = [
    Math.floor(value / 3600),
    Math.floor(value / 60) % 60,
    value % 60
  ];
  const two = (n: number) => String(n).padStart(2, '0');
  return hours > 0 ? `${hours}:${two(minutes)}:${two(rest)}` : `${minutes}:${two(rest)}`;
}

/** Heure de la station telle que l'API la donne. */
export const clockOf = (iso: string) => iso.slice(11, 19);

/**
 * Ligne après laquelle poser `id` pour qu'il prenne la place de `target`, ou nul pour la tête.
 * Sans effet quand la ligne y est déjà.
 */
export function afterFor(
  lines: { id: string }[],
  id: string,
  target: number
): string | null | false {
  const from = lines.findIndex((line) => line.id === id);
  if (from < 0 || target < 0 || target >= lines.length || target === from) return false;
  const others = lines.filter((line) => line.id !== id);
  return target === 0 ? null : others[target - 1].id;
}

export const cuttableSeconds = (lines: RundownLine[]) =>
  lines.filter((line) => line.toCut).reduce((total, line) => total + line.durationSeconds, 0);

export const emptyContent = (): RundownContent => ({
  type: 'mic',
  label: '',
  artist: null,
  durationSeconds: 60,
  fixedTime: null,
  toCut: false,
  audioAssetId: null
});

export const contentOf = (line: RundownLine): RundownContent => ({
  type: line.type,
  label: line.label,
  artist: line.artist,
  durationSeconds: line.durationSeconds,
  fixedTime: line.fixedTime,
  toCut: line.toCut,
  audioAssetId: line.audioAssetId
});
