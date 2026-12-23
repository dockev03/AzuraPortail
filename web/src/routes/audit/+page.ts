import { auditActions, auditEntries, users } from '#lib/api.ts';
import { adminSession } from '#lib/guard.ts';

export async function load() {
  await adminSession();
  const [first, actions, people] = await Promise.all([auditEntries({}), auditActions(), users()]);
  return { first, actions, people };
}
