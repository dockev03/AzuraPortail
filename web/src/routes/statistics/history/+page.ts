import { ApiError } from '#lib/api.ts';
import { statisticsSession } from '#lib/guard.ts';
import { history, historyQuery, historyScopes, startScope, startSpan } from '#lib/history.ts';

export async function load({ url }) {
  await statisticsSession();
  const value = (name: string) => url.searchParams.get(name) ?? '';
  const scopes = await historyScopes();
  const showId = startScope(scopes, value('showId'));
  const filter = {
    showId: showId ?? '',
    span: startSpan(value('span'), showId ?? ''),
    from: value('from'),
    to: value('to'),
    compare: value('compare') === 'true'
  };
  if (showId === null) return { scopes, filter, history: null, error: '' };
  try {
    return { scopes, filter, history: await history(historyQuery(filter)), error: '' };
  } catch (cause) {
    // Dates refusées : le formulaire reste, pour les corriger.
    if (cause instanceof ApiError && cause.status === 400) {
      return { scopes, filter, history: null, error: cause.message };
    }
    throw cause;
  }
}
