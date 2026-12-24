import { redirect } from '@sveltejs/kit';
import { currentSession, dashboard } from '#lib/api.ts';

export async function load() {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  const hasRole = !session.otpSetupRequired && session.roles.length > 0;
  return { session, board: hasRole ? await dashboard() : null };
}
