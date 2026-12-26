import { redirect } from '@sveltejs/kit';
import { currentSession, shows, sounds } from '#lib/api.ts';

export async function load() {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  if (session.otpSetupRequired) redirect(307, '/');
  const [list, programmes] = await Promise.all([sounds(), shows()]);
  return { accountId: session.userId, sounds: list, shows: programmes };
}
