import { error } from '@sveltejs/kit';
import { advertisers, ApiError, campaign, campaignProof } from '#lib/api.ts';
import { adSession } from '#lib/guard.ts';

export async function load({ params }) {
  await adSession();
  const [sheet, companies] = await Promise.all([
    campaign(params.id).catch((cause: unknown) => {
      if (cause instanceof ApiError && cause.status === 404) error(404, cause.message);
      throw cause;
    }),
    advertisers()
  ]);
  // Jamais validée : rien n'a pu être diffusé.
  const proof = sheet.placement ? await campaignProof(params.id) : null;
  return { campaign: sheet, advertisers: companies, proof };
}
