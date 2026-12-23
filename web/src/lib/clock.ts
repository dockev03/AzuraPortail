/** Date et heure de la station ; `elsewhere` : le navigateur affiche une autre heure. */
export function stationClock(
  now: Date,
  timeZone: string | null,
  browserZone = Intl.DateTimeFormat().resolvedOptions().timeZone
) {
  const format = (zone: string, options: Intl.DateTimeFormatOptions) =>
    new Intl.DateTimeFormat('fr-FR', { ...options, timeZone: zone }).format(now);
  const zone = timeZone ?? browserZone;
  const full: Intl.DateTimeFormatOptions = { dateStyle: 'short', timeStyle: 'short' };
  return {
    date: format(zone, { weekday: 'long', day: 'numeric', month: 'long' }),
    time: format(zone, { hour: '2-digit', minute: '2-digit' }),
    elsewhere: format(zone, full) !== format(browserZone, full)
  };
}
