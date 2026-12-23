import { currentSession } from '#lib/api.ts';

export async function load() {
  // API injoignable : la page s'affiche quand même, l'erreur viendra à l'envoi.
  const session = await currentSession().catch(() => null);
  return { codeExpected: session?.otpPending ?? false };
}
