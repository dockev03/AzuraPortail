import { redirect } from '@sveltejs/kit';
import { currentSession, studio } from '#lib/api.ts';

export async function load() {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  if (session.otpSetupRequired) redirect(307, '/');
  return { studio: await studio() };
}
