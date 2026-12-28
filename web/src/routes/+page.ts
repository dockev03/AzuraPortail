import { redirect } from '@sveltejs/kit';
import { currentSession, dashboard, publishedSchedule } from '#lib/api.ts';
import { isAdmin } from '#lib/nav.ts';
import { needsReminder, setupState } from '#lib/setup.ts';

export async function load() {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  const hasRole = !session.otpSetupRequired && session.roles.length > 0;
  if (!hasRole) return { session, board: null, schedule: null, remindSetup: false };
  // La grille illisible ne prive pas du reste de l'accueil.
  const [board, schedule, remindSetup] = await Promise.all([
    dashboard(),
    publishedSchedule().catch(() => null),
    isAdmin(session) ? setupState().then(needsReminder, () => false) : Promise.resolve(false)
  ]);
  return { session, board, schedule, remindSetup };
}
