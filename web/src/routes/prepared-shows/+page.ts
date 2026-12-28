import { redirect } from '@sveltejs/kit';
import { currentSession } from '#lib/api.ts';
import { preparedSlots } from '#lib/prepared-shows.ts';

export async function load() {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  if (session.otpSetupRequired) redirect(307, '/');
  return preparedSlots();
}
