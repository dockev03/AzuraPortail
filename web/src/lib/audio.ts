/** « 3:07 » ou « 1:02:03 ». */
export function duration(ms: number): string {
  const total = Math.round(ms / 1000);
  const hours = Math.floor(total / 3600);
  const minutes = Math.floor((total % 3600) / 60);
  const seconds = String(total % 60).padStart(2, '0');
  return hours
    ? `${hours}:${String(minutes).padStart(2, '0')}:${seconds}`
    : `${minutes}:${seconds}`;
}

/** Une décimale : « -16,2 », ou un tiret pour un son muet. */
export const decimal = (value: number | null) =>
  value === null
    ? '-'
    : value.toLocaleString('fr-FR', { minimumFractionDigits: 1, maximumFractionDigits: 1 });

/** Crêtes reçues en base64, ramenées à `count` barres de 0 à 1. */
export function bars(peaks: string, count: number): number[] {
  const bytes = Array.from(atob(peaks), (char) => char.charCodeAt(0));
  const length = Math.min(count, bytes.length);
  return Array.from({ length }, (_, i) => {
    const slice = bytes.slice(
      Math.floor((i * bytes.length) / length),
      Math.floor(((i + 1) * bytes.length) / length)
    );
    return Math.max(...slice) / 255;
  });
}
