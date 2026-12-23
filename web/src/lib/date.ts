/**
 * Date et heure telles que l'API les donne, à l'heure de la station : le fuseau du navigateur ne
 * doit pas les déplacer.
 */
export function stationTime(iso: string): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}:\d{2})/.exec(iso);
  if (!match) return iso;
  const [, year, month, day, time] = match;
  return `${day}/${month}/${year} ${time}`;
}
