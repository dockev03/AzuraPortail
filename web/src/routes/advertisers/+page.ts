import { advertisers } from '#lib/api.ts';
import { adSession } from '#lib/guard.ts';

export async function load() {
  const { write } = await adSession();
  return { advertisers: await advertisers(), canWrite: write };
}
