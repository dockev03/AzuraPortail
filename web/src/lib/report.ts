import { day } from '#lib/campaigns.ts';

/** Instant à l’heure de la station : lu tel quel, sans passer par le fuseau du navigateur. */
export const stationStamp = (instant: string) =>
  `${day(instant.slice(0, 10))} ${instant.slice(11, 19)}`;

export const extractUrl = (campaignId: string, placementId: string, download = false) =>
  `/api/campaigns/${campaignId}/report/passages/${placementId}/audio${download ? '?download=true' : ''}`;
