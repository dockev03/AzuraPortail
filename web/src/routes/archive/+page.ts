import { redirect } from '@sveltejs/kit';
import { archiveDay, currentSession } from '#lib/api.ts';
import { dateIn } from '#lib/archive.ts';
import { hasArchive } from '#lib/nav.ts';

export async function load({ url, parent }) {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  if (!hasArchive(session)) redirect(307, '/');
  const { branding } = await parent();
  const date = url.searchParams.get('date') ?? dateIn(new Date(), branding.timeZone);
  return { day: await archiveDay(date) };
}
