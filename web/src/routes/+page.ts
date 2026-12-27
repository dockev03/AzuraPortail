import { redirect } from '@sveltejs/kit';
import { currentSession, dashboard, publishedSchedule } from '#lib/api.ts';

export async function load() {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  const hasRole = !session.otpSetupRequired && session.roles.length > 0;
  if (!hasRole) return { session, board: null, schedule: null };
  // La grille illisible ne prive pas du reste de l'accueil.
  const [board, schedule] = await Promise.all([dashboard(), publishedSchedule().catch(() => null)]);
  return { session, board, schedule };
}
