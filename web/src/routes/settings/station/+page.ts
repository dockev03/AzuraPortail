import { redirect } from '@sveltejs/kit';
import { currentSession } from '#lib/api.ts';
import { stationSettings } from '#lib/station.ts';

export async function load() {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  // L'API refuse de toute façon : ceci évite seulement une page d'erreur.
  if (session.otpSetupRequired || !session.roles.some((grant) => grant.role === 'admin')) {
    redirect(307, '/');
  }
  return { station: await stationSettings() };
}
