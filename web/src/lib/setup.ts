import { request } from '#lib/api.ts';

/** Dans l'ordre de l'assistant. */
export const setupSteps = ['admin', 'station', 'theme', 'azuracast', 'mail'] as const;
export type SetupStep = (typeof setupSteps)[number];

export interface SetupState {
  done: SetupStep[];
  completed: boolean;
  dismissed: boolean;
  /** Admins avec mot de passe et double authentification. */
  admins: number;
  azuracast: {
    address: string | null;
    stationId: number;
    hasKey: boolean;
    configured: boolean;
  };
  mail: {
    host: string | null;
    port: number;
    security: 'start_tls' | 'tls' | 'none';
    from: string | null;
    hasUser: boolean;
    hasPassword: boolean;
    configured: boolean;
  };
}

export type AzuraCastFailure =
  | 'azuracast_not_configured'
  | 'azuracast_unreachable'
  | 'azuracast_timeout'
  | 'azuracast_unauthorized'
  | 'azuracast_not_found'
  | 'azuracast_rejected'
  | 'azuracast_invalid_response';

export type SmtpFailure =
  | 'smtp_not_configured'
  | 'smtp_insecure'
  | 'smtp_unreachable'
  | 'smtp_timeout'
  | 'smtp_tls'
  | 'smtp_unsupported'
  | 'smtp_auth'
  | 'smtp_rejected'
  | 'smtp_failed';

export interface AzuraCastTest {
  ok: boolean;
  checks: { name: 'media' | 'plugin'; code: AzuraCastFailure | null }[];
}

export interface MailTest {
  ok: boolean;
  code: SmtpFailure | null;
  to: string;
}

/** La première étape qui reste à faire : c'est là que l'assistant reprend. */
export const resumeAt = (done: SetupStep[]): SetupStep =>
  setupSteps.find((step) => !done.includes(step)) ?? 'admin';

/** Étape voisine, sans sortir de la liste. */
export const neighbour = (step: SetupStep, offset: -1 | 1): SetupStep | undefined =>
  setupSteps[setupSteps.indexOf(step) + offset];

export const needsReminder = (state: SetupState) => !state.completed && !state.dismissed;

export const setupState = () => request<SetupState>('GET', '/api/settings/setup');

/** Les liaisons ne sont validées que par leur essai. */
export const confirmStep = (step: 'admin' | 'station' | 'theme') =>
  request<void>('PUT', `/api/settings/setup/steps/${step}`);

export const dismissSetup = (dismissed: boolean) =>
  request<void>('PUT', '/api/settings/setup/dismissed', { dismissed });

export const testAzuraCast = () =>
  request<AzuraCastTest>('POST', '/api/settings/setup/tests/azuracast');

export const testMail = () => request<MailTest>('POST', '/api/settings/setup/tests/mail');

/** Les tâches de fond envoient les e-mails de tous les jours. */
export const workerRunning = () =>
  fetch('/health/worker').then(
    (response) => response.ok,
    () => false
  );
