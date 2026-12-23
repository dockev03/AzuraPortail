import { adminSession } from '#lib/guard.ts';
import { stationSettings } from '#lib/station.ts';

export async function load() {
  await adminSession();
  return { station: await stationSettings() };
}
