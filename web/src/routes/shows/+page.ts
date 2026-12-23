import { shows } from '#lib/api.ts';
import { adminSession } from '#lib/guard.ts';

export async function load() {
  await adminSession();
  return { shows: await shows() };
}
