import { redirect } from '@sveltejs/kit';
import { currentSession } from '#lib/api.ts';
import { isAdmin } from '#lib/nav.ts';

/** L'API refuse de toute façon : ceci évite seulement une page d'erreur. */
export async function adminSession() {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  if (!isAdmin(session)) redirect(307, '/');
  return session;
}
