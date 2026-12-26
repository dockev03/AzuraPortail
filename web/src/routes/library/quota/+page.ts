import { librarySession } from '#lib/guard.ts';
import { quota } from '#lib/quota.ts';

export async function load({ url }) {
  await librarySession();
  const from = url.searchParams.get('from') ?? '';
  return { quota: await quota(from, url.searchParams.get('to') ?? '') };
}
