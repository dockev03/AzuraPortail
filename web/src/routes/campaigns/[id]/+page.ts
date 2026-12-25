import { error } from '@sveltejs/kit';
import { advertisers, ApiError, campaign, campaignReport } from '#lib/api.ts';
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
  // Jamais validée : rien n’a pu passer.
  const report = sheet.placement ? await campaignReport(params.id) : null;
  return { campaign: sheet, advertisers: companies, report };
}
