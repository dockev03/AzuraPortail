import { redirect } from '@sveltejs/kit';
import {
  currentSession,
  publishedSchedule,
  scheduleDraft,
  scheduleVersions,
  shows,
  slots
} from '#lib/api.ts';
import { canPublishSchedule } from '#lib/nav.ts';

export async function load() {
  const session = await currentSession();
  if (!session || session.otpPending) redirect(307, '/login');
  if (session.otpSetupRequired) redirect(307, '/');
  const canEdit = canPublishSchedule(session);
  const [published, appointments, programmes, draft, versions] = await Promise.all([
    publishedSchedule(),
    slots(),
    shows(),
    canEdit ? scheduleDraft() : null,
    canEdit ? scheduleVersions() : []
  ]);
  return { published, appointments, shows: programmes, draft, versions };
}
