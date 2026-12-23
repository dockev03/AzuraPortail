import { shows, users } from '#lib/api.ts';
import { adminSession } from '#lib/guard.ts';

export async function load() {
  await adminSession();
  const [programmes, accounts] = await Promise.all([shows(), users()]);
  return { shows: programmes, accounts: accounts.filter((account) => account.isActive) };
}
