import { redirect } from '@sveltejs/kit';
import { currentSession, otp } from '#lib/api.ts';

export async function load() {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  return { otp: await otp() };
}
