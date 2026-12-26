import { airLogSession } from '#lib/guard.ts';
import { airLog, logQuery } from '#lib/statistics.ts';

export async function load({ url }) {
  await airLogSession();
  const dressing = url.searchParams.get('dressing') === 'true';
  const parameters = logQuery({
    from: url.searchParams.get('from') ?? '',
    to: url.searchParams.get('to') ?? '',
    dressing
  });
  return { log: await airLog(parameters), dressing };
}
