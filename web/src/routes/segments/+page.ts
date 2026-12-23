import { redirect } from '@sveltejs/kit';
import { currentSession, segments, shows, slots, sounds } from '#lib/api.ts';

export async function load() {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  if (session.otpSetupRequired) redirect(307, '/');
  const [list, programmes, recurring, library] = await Promise.all([
    segments(),
    shows(),
    slots(),
    sounds()
  ]);
  return {
    segments: list,
    shows: programmes,
    slots: recurring,
    sounds: library,
    canManageSlots: session.roles.some((grant) => ['station_manager', 'admin'].includes(grant.role))
  };
}
