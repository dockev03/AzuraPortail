import { redirect } from '@sveltejs/kit';
import { currentSession, planning } from '#lib/api.ts';
import { hasPlanning } from '#lib/planning.ts';

export async function load() {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  if (!hasPlanning(session)) redirect(307, '/');
  return { planning: await planning() };
}
