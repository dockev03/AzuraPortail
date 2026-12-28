import { error, redirect } from '@sveltejs/kit';
import { ApiError, currentSession, shows, sounds } from '#lib/api.ts';
import { prepared } from '#lib/prepared-shows.ts';

export async function load({ params }) {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  if (session.otpSetupRequired) redirect(307, '/');
  const list = await prepared(params.id).catch((cause: unknown) => {
    if (cause instanceof ApiError && cause.status === 404) error(404, cause.message);
    throw cause;
  });
  // Le programmateur musical ne dépose pas de sons : il prépare sans voix.
  const [programmes, library] = await Promise.all([
    shows().catch(() => []),
    sounds().catch(() => [])
  ]);
  const allowed = new Set(
    programmes.filter((show) => show.isActive && show.canDeposit).map((show) => show.id)
  );
  return {
    list,
    sounds: library.filter(
      (sound) =>
        sound.canEdit &&
        sound.status === 'ready' &&
        !sound.isExpired &&
        sound.showId !== null &&
        allowed.has(sound.showId)
    )
  };
}
