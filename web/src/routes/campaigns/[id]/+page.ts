import { error } from '@sveltejs/kit';
import { advertisers, ApiError, campaign } from '#lib/api.ts';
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
  return { campaign: sheet, advertisers: companies };
}
