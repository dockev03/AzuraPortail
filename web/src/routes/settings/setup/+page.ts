import { adminSession } from '#lib/guard.ts';
import { setupState, workerRunning } from '#lib/setup.ts';
import { stationSettings } from '#lib/station.ts';

export async function load() {
  await adminSession();
  const [setup, station, worker] = await Promise.all([
    setupState(),
    stationSettings(),
    workerRunning()
  ]);
  return { setup, station, worker };
}
