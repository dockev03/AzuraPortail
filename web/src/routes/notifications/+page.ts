import { redirect } from '@sveltejs/kit';
import { currentSession, notifications, preferences } from '#lib/api.ts';

export async function load() {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  if (session.otpSetupRequired) redirect(307, '/');
  const [list, settings] = await Promise.all([notifications(), preferences()]);
  return { list, settings };
}
