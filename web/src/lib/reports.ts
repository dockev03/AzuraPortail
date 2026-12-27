import { request } from '#lib/api.ts';
import type { MessageKey } from '#lib/i18n/index.ts';

export interface ShowReport {
  date: string;
  key: string;
  show: string;
  start: string;
  end: string;
  sentAt: string | null;
  recipients: number | null;
  complete: boolean | null;
}

export interface ShowReportList {
  from: string;
  to: string;
  items: ShowReport[];
}

export const reportQuery = (filter: { from: string; to: string }) =>
  new URLSearchParams(Object.entries(filter).filter(([, value]) => value !== '')).toString();

export const showReports = (parameters: string) =>
  request<ShowReportList>('GET', `/api/reports${parameters ? `?${parameters}` : ''}`);

export const reportLink = (report: Pick<ShowReport, 'date' | 'key'>) =>
  `/api/reports/${report.date}/${report.key}/pdf`;

/** Ce qu'il est advenu de l'envoi automatique. */
export function sending(report: Pick<ShowReport, 'sentAt' | 'recipients'>): MessageKey {
  if (report.sentAt === null) return 'reports.not_sent';
  return report.recipients === 0 ? 'reports.nobody' : 'reports.sent';
}
