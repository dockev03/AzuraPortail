import { adRules } from '#lib/api.ts';
import { adSession } from '#lib/guard.ts';
import { isAdmin } from '#lib/nav.ts';

export async function load() {
  const { session } = await adSession();
  return { rules: await adRules(), canEdit: isAdmin(session) };
}
