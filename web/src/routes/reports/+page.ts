import { statisticsSession } from '#lib/guard.ts';
import { reportQuery, showReports } from '#lib/reports.ts';

export async function load({ url }) {
  await statisticsSession();
  return {
    reports: await showReports(
      reportQuery({
        from: url.searchParams.get('from') ?? '',
        to: url.searchParams.get('to') ?? ''
      })
    )
  };
}
