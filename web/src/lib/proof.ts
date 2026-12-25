import type { ProofAiring } from '#lib/api.ts';

export const proofFileUrl = (campaignId: string, format: 'pdf' | 'csv') =>
  `/api/campaigns/${campaignId}/proof/${format}`;

/** Export d'une campagne close, ou de toutes sans identifiant. */
export const closureFileUrl = (format: 'json' | 'csv', campaignId?: string) =>
  campaignId ? `/api/campaigns/${campaignId}/closure/${format}` : `/api/closures/${format}`;

export const extractUrl = (campaignId: string, airingId: string, download = false) =>
  `/api/campaigns/${campaignId}/proof/airings/${airingId}/audio${download ? '?download=true' : ''}`;

/** « 10/06/2026 07:00:00 (+02:00) » : l'heure de la station telle que reçue, sans passer par le navigateur. */
export function airedAt({ at }: Pick<ProofAiring, 'at'>): string | null {
  const match =
    at && /^(\d{4})-(\d{2})-(\d{2})T(\d{2}:\d{2}:\d{2})(?:\.\d+)?([+-]\d{2}:\d{2})/.exec(at);
  if (!match) return null;
  const [, year, month, day, time, offset] = match;
  return `${day}/${month}/${year} ${time} (${offset})`;
}
