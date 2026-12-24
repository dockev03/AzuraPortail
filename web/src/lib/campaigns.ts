import type { Campaign, CampaignSheet, CampaignWindow } from '#lib/api.ts';
import { WEEK } from '#lib/schedule.ts';

export const newWindow = (): CampaignWindow => ({
  days: WEEK.slice(0, 5),
  start: '07:00',
  end: '09:00',
  weight: 1
});

/** Le serveur reste seul juge : ceci évite seulement un envoi voué au refus. */
export const isValidWindow = ({ days, start, end }: CampaignWindow) =>
  days.length > 0 &&
  start !== '' &&
  end !== '' &&
  (end.startsWith('00:00') || start.slice(0, 5) < end.slice(0, 5));

export const isValidSheet = (sheet: CampaignSheet) =>
  sheet.advertiserId !== '' &&
  sheet.name.trim() !== '' &&
  sheet.startDate !== '' &&
  sheet.endDate >= sheet.startDate &&
  sheet.plannedAirings >= 1 &&
  sheet.windows.length > 0 &&
  sheet.windows.every(isValidWindow);

export const sheetOf = (campaign?: Campaign, advertiserId = ''): CampaignSheet => ({
  advertiserId: campaign?.summary.advertiserId ?? advertiserId,
  name: campaign?.summary.name ?? '',
  startDate: campaign?.summary.startDate ?? '',
  endDate: campaign?.summary.endDate ?? '',
  plannedAirings: campaign?.summary.plannedAirings ?? 1,
  priority: campaign?.summary.priority ?? 3,
  externalRef: campaign?.externalRef ?? null,
  windows: campaign?.windows.map((window) => ({
    days: [...window.days],
    start: window.start.slice(0, 5),
    end: window.end.slice(0, 5),
    weight: window.weight
  })) ?? [newWindow()]
});

/** Date sans heure : lue telle quelle, sans passer par le fuseau du navigateur. */
export const day = (date: string) => date.split('-').reverse().join('/');
