import { redirect } from '@sveltejs/kit';
import { currentSession } from '#lib/api.ts';
import { adRights, isAdmin, libraryRights } from '#lib/nav.ts';

/** L'API refuse de toute façon : ceci évite seulement une page d'erreur. */
export async function adminSession() {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  if (!isAdmin(session)) redirect(307, '/');
  return session;
}

export async function adSession() {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  if (!adRights(session).read) redirect(307, '/');
  return { session, ...adRights(session) };
}

export async function librarySession() {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  if (!libraryRights(session).read) redirect(307, '/');
  return session;
}
