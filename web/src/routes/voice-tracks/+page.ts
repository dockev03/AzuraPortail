import { redirect } from '@sveltejs/kit';
import { currentSession, shows, sounds, voiceTracks } from '#lib/api.ts';

export async function load() {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  if (session.otpSetupRequired) redirect(307, '/');
  const [list, programmes, library] = await Promise.all([voiceTracks(), shows(), sounds()]);
  const allowed = new Set(
    programmes.filter((show) => show.isActive && show.canDeposit).map((show) => show.id)
  );
  return {
    items: list.items,
    canChain: list.canChain,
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
