import { advertisers, campaigns } from '#lib/api.ts';
import { adSession } from '#lib/guard.ts';

export async function load() {
  const { write } = await adSession();
  const [list, companies] = await Promise.all([campaigns(), advertisers()]);
  return { campaigns: list, advertisers: companies, canWrite: write };
}
