import { error, redirect } from '@sveltejs/kit';
import { ApiError, currentSession } from '#lib/api.ts';
import { recording } from '#lib/recordings.ts';

export async function load({ params }) {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  if (session.otpSetupRequired) redirect(307, '/');
  try {
    return { recording: await recording(params.id) };
  } catch (cause) {
    if (cause instanceof ApiError && cause.status === 404) error(404, cause.message);
    throw cause;
  }
}
