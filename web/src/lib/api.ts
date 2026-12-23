import { errorMessage } from '#lib/i18n/index.ts';

export type Role =
  'contributor' | 'editor' | 'host' | 'music_programmer' | 'station_manager' | 'sales' | 'admin';

export interface Session {
  userId: string;
  email: string;
  name: string;
  roles: { role: Role; showId: string | null }[];
  otpSetupRequired: boolean;
  /** Mot de passe accepté, code encore attendu : rien d'autre n'est permis. */
  otpPending: boolean;
  csrfToken: string;
}

/** Erreur de l'API. `message` est déjà traduit. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly code: string | undefined
  ) {
    super(errorMessage(code));
  }
}

let csrfToken: string | undefined;

/** Un `Blob` part tel quel, tout le reste en JSON. */
export async function request<T>(
  method: string,
  path: string,
  body?: unknown,
  extra: Record<string, string> = {}
): Promise<T> {
  const headers: Record<string, string> = { ...extra };
  const file = body instanceof Blob;
  if (body !== undefined) {
    headers['Content-Type'] = file ? body.type || 'application/octet-stream' : 'application/json';
  }
  if (method !== 'GET' && csrfToken) headers['X-CSRF-Token'] = csrfToken;

  let response: Response;
  try {
    response = await fetch(path, {
      method,
      headers,
      body: body === undefined ? undefined : file ? body : JSON.stringify(body)
    });
  } catch {
    throw new ApiError(0, 'network');
  }

  if (!response.ok) {
    const problem = await response.json().catch(() => undefined);
    throw new ApiError(response.status, problem?.code);
  }
  return response.status === 204 ? (undefined as T) : response.json();
}

/** Session en cours, ou `null` si personne n'est connecté. */
export async function currentSession(): Promise<Session | null> {
  try {
    const session = await request<Session>('GET', '/api/session');
    csrfToken = session.csrfToken;
    return session;
  } catch (error) {
    if (error instanceof ApiError && error.status === 401) {
      csrfToken = undefined;
      return null;
    }
    throw error;
  }
}

export const login = (email: string, password: string) =>
  request<void>('POST', '/api/session', { email, password });

/** Code de l'application ou code de secours : fin de la connexion, ou avant une action sensible. */
export const sendCode = (code: string, trustDevice = false) =>
  request<void>('POST', '/api/session/otp', { code, trustDevice });

export async function logout(): Promise<void> {
  await request<void>('DELETE', '/api/session');
  csrfToken = undefined;
}

export const acceptInvitation = (token: string, password: string) =>
  request<void>('POST', '/api/invitations/accept', { token, password });

export interface TrustedDevice {
  id: string;
  name: string;
}

export interface Otp {
  isActive: boolean;
  isMandatory: boolean;
  recoveryCodesLeft: number;
  trustedDevices: TrustedDevice[];
}

export interface OtpSetup {
  secret: string;
  uri: string;
}

export const otp = () => request<Otp>('GET', '/api/account/otp');

export const setupOtp = () => request<OtpSetup>('POST', '/api/account/otp/setup');

export const confirmOtp = (code: string) =>
  request<{ recoveryCodes: string[] }>('POST', '/api/account/otp/confirm', { code });

export const renewRecoveryCodes = () =>
  request<{ recoveryCodes: string[] }>('POST', '/api/account/otp/recovery-codes');

export const disableOtp = () => request<void>('DELETE', '/api/account/otp');

export const revokeTrustedDevice = (id: string) =>
  request<void>('DELETE', `/api/account/otp/trusted-devices/${id}`);

export interface AuditEntry {
  id: string;
  at: string;
  actor: string;
  actionLabel: string;
  object: string;
  before: unknown;
  after: unknown;
}

export interface AuditFilter {
  from?: string;
  to?: string;
  actorId?: string;
  action?: string;
}

/** Paramètres d'adresse, sans les filtres laissés vides. */
export function auditQuery(filter: AuditFilter, cursor?: string): string {
  const entries = Object.entries({ ...filter, cursor }).filter(
    (entry): entry is [string, string] => !!entry[1]
  );
  return new URLSearchParams(entries).toString();
}

export const auditEntries = (filter: AuditFilter, cursor?: string) =>
  request<{ entries: AuditEntry[]; next: string | null }>(
    'GET',
    `/api/audit?${auditQuery(filter, cursor)}`
  );

export const auditActions = () =>
  request<{ code: string; label: string }[]>('GET', '/api/audit/actions');

export interface Account {
  id: string;
  email: string;
  name: string;
  isActive: boolean;
  hasPassword: boolean;
  otpActive: boolean;
  lastLoginAt: string | null;
  roles: Session['roles'];
}

/** Lien montré une seule fois. */
export interface Invitation {
  userId: string;
  link: string;
  expiresAt: string;
}

export const users = () => request<Account[]>('GET', '/api/users');

export const inviteUser = (email: string, name: string, roles: Session['roles']) =>
  request<Invitation>('POST', '/api/users', { email, name, roles });

export const updateUser = (id: string, name: string, isActive: boolean) =>
  request<void>('PUT', `/api/users/${id}`, { name, isActive });

export const setRoles = (id: string, roles: Session['roles']) =>
  request<void>('PUT', `/api/users/${id}/roles`, { roles });

export const deleteUser = (id: string) => request<void>('DELETE', `/api/users/${id}`);

export const renewInvitation = (id: string) =>
  request<Invitation>('POST', `/api/users/${id}/invitation`);

export const closeSessions = (id: string) => request<void>('DELETE', `/api/users/${id}/sessions`);

export const resetOtp = (id: string) => request<void>('DELETE', `/api/users/${id}/otp`);

/** `segment` : chronique. */
export type ShowKind = 'program' | 'segment';

export type MemberRole = 'host' | 'contributor';

export interface Member {
  userId: string;
  role: MemberRole;
  name?: string;
}

export interface Show {
  id: string;
  name: string;
  kind: ShowKind;
  isActive: boolean;
  image: string | null;
  members: Member[];
  canDeposit: boolean;
  /** Durée attendue d'un son, en secondes. */
  expectedSeconds: number | null;
}

export const shows = () => request<Show[]>('GET', '/api/shows');

export type ShowSheet = Pick<Show, 'name' | 'kind' | 'isActive' | 'expectedSeconds'>;

export const createShow = (sheet: ShowSheet) => request<Show>('POST', '/api/shows', sheet);

export const updateShow = (id: string, sheet: ShowSheet) =>
  request<void>('PUT', `/api/shows/${id}`, sheet);

export const setMembers = (id: string, members: Member[]) =>
  request<void>('PUT', `/api/shows/${id}/members`, {
    members: members.map(({ userId, role }) => ({ userId, role }))
  });

export const setShowImage = (id: string, file: Blob) =>
  request<void>('PUT', `/api/shows/${id}/image`, file);

export const removeShowImage = (id: string) => request<void>('DELETE', `/api/shows/${id}/image`);

export interface SoundVersion {
  id: string;
  /** `correction` : fabriquée par le portail. */
  origin: 'upload' | 'recording' | 'edit' | 'montage' | 'correction';
  durationMs: number | null;
  lufs: number | null;
  peakDb: number | null;
  leadingSilenceMs: number | null;
  trailingSilenceMs: number | null;
  /** Crêtes de 0 à 255, en base64. */
  peaks: string | null;
}

export type SoundWarning = 'silent' | 'clipped' | 'silent_channel' | 'off_target' | 'duration';

export interface Sound {
  id: string;
  showId: string | null;
  title: string;
  owner: string;
  status: 'processing' | 'ready' | 'rejected';
  rejection: 'not_audio' | 'too_long' | 'analysis_failed' | null;
  durationMs: number | null;
  createdAt: string;
  /** Version retenue pour l'antenne. */
  versionId: string | null;
  versions: SoundVersion[];
  warnings: SoundWarning[];
  canEdit: boolean;
}

export const sounds = () => request<Sound[]>('GET', '/api/sounds');

export const chooseVersion = (id: string, versionId: string) =>
  request<void>('PUT', `/api/sounds/${id}/version`, { versionId });

export const deleteSound = (id: string) => request<void>('DELETE', `/api/sounds/${id}`);

export interface Notification {
  id: string;
  createdAt: string;
  title: string;
  text: string;
  isRead: boolean;
}

export const notifications = () =>
  request<{ items: Notification[]; unread: number }>('GET', '/api/notifications');

export const markRead = (id: string) => request<void>('POST', `/api/notifications/${id}/read`);

export const markAllRead = () => request<void>('POST', '/api/notifications/read-all');

export const preferences = () =>
  request<{ emailDigest: boolean }>('GET', '/api/notifications/preferences');

export const savePreferences = (emailDigest: boolean) =>
  request<void>('PUT', '/api/notifications/preferences', { emailDigest });

export type DeviceKind = 'antenna_live' | 'encoder';

export interface Device {
  id: string;
  name: string;
  kind: DeviceKind;
  status: 'pending' | 'expired' | 'paired' | 'revoked';
  lastSeenAt: string | null;
}

export const devices = () => request<Device[]>('GET', '/api/devices');

export const createDevice = (name: string, kind: DeviceKind) =>
  request<{ id: string; code: string }>('POST', '/api/devices', { name, kind });

export const revokeDevice = (id: string) => request<void>('DELETE', `/api/devices/${id}`);
