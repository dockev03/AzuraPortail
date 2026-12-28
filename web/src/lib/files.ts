/** « 850 ko », « 48 Mo » : en décimal, à la française. */
export function fileSize(bytes: number) {
  const format = (value: number, digits: number) =>
    new Intl.NumberFormat('fr-FR', { maximumFractionDigits: digits }).format(value);
  if (bytes < 1_000_000) return `${format(Math.max(bytes / 1000, bytes && 1), 0)} ko`;
  return `${format(bytes / 1_000_000, 1)} Mo`;
}
