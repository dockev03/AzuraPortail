import { musicPlan } from '#lib/clocks.ts';
import { librarySession } from '#lib/guard.ts';
import { quota } from '#lib/quota.ts';

export async function load() {
  await librarySession();
  const plan = await musicPlan();
  const tomorrow = new Date(`${plan.today}T00:00:00Z`);
  tomorrow.setUTCDate(tomorrow.getUTCDate() + 1);
  return { plan, quota: await quota(plan.today, tomorrow.toISOString().slice(0, 10)) };
}
