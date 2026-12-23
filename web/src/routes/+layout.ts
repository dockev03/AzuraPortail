import { currentSession, notifications } from '#lib/api.ts';
import { branding } from '#lib/station.ts';

export const ssr = false;
export const prerender = false;

export async function load({ url }) {
  // Relu à chaque page : la session, les droits et le compteur restent à jour.
  const hidden = url.pathname.startsWith('/login') || url.pathname.startsWith('/invitation');
  const session = hidden ? null : await currentSession().catch(() => null);
  const signedIn = session && !session.otpPending ? session : null;
  const unread =
    signedIn && !signedIn.otpSetupRequired
      ? await notifications()
          .then((list) => list.unread)
          .catch(() => 0)
      : 0;
  return { branding: await branding(), shell: signedIn, unread };
}
