import { redirect } from '@sveltejs/kit';
import { currentSession, rundownSlots } from '#lib/api.ts';

export async function load() {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  if (session.otpSetupRequired) redirect(307, '/');
  return { session, slots: await rundownSlots() };
}
