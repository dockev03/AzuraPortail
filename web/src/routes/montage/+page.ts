import { redirect } from '@sveltejs/kit';
import { currentSession, montageTasks } from '#lib/api.ts';

export async function load() {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  if (session.otpSetupRequired) redirect(307, '/');
  return { tasks: await montageTasks() };
}
