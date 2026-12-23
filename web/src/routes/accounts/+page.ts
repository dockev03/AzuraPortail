import { shows, users } from '#lib/api.ts';
import { adminSession } from '#lib/guard.ts';

export async function load() {
  const session = await adminSession();
  const [accounts, programmes] = await Promise.all([users(), shows()]);
  return { session, accounts, shows: programmes };
}
