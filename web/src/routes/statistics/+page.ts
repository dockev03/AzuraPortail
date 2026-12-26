import { statisticsSession } from '#lib/guard.ts';
import { audience, audienceQuery } from '#lib/statistics.ts';

export async function load({ url }) {
  await statisticsSession();
  const value = (name: string) => url.searchParams.get(name) ?? '';
  return {
    audience: await audience(
      audienceQuery({
        view: value('view'),
        from: value('from'),
        to: value('to'),
        weeks: value('weeks')
      })
    )
  };
}
