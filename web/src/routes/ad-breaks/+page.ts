import { adBreaks, adPlan, jingles } from '#lib/api.ts';
import { adSession } from '#lib/guard.ts';

export async function load({ url }) {
  const { session } = await adSession();
  const [screens, sounds, plan] = await Promise.all([
    adBreaks(),
    jingles(),
    adPlan(url.searchParams.get('date'))
  ]);
  // Les écrans sont au responsable d'antenne et à l'admin, pas au commercial.
  const canEdit = session.roles.some(
    (grant) => grant.showId === null && ['station_manager', 'admin'].includes(grant.role)
  );
  return { screens, jingles: sounds, plan, canEdit };
}
