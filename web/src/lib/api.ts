import type { SoundEdit } from '#lib/edits.ts';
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
  // 202 et 204 n'ont pas de corps.
  return response.status === 204 || response.status === 202 ? (undefined as T) : response.json();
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
  description: string | null;
  reviewMode: ReviewMode;
  canPlaceStrict: boolean;
  /** Validité donnée aux sons déposés, en heures. */
  validityHours: number | null;
}

export type ReviewMode = 'direct' | 'review';

export const shows = () => request<Show[]>('GET', '/api/shows');

export type ShowSheet = Pick<
  Show,
  'name' | 'kind' | 'isActive' | 'expectedSeconds' | 'description' | 'reviewMode' | 'validityHours'
>;

/** Exception de validation d'une personne. */
export interface Policy {
  userId: string;
  reviewMode: ReviewMode | null;
  canApprove: boolean;
}

export const policies = (id: string) => request<Policy[]>('GET', `/api/shows/${id}/policies`);

export const setPolicies = (id: string, list: Policy[]) =>
  request<void>('PUT', `/api/shows/${id}/policies`, { policies: list });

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
  /** Points d'une découpe (`edit`), sur l'original. */
  edit: SoundEdit | null;
}

/** Découpe demandée et pas encore rendue, ou en échec. */
export type EditStatus = 'rendering' | 'failed' | null;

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
  /** Fin de validité, heure de la station. */
  expires: LocalTime | null;
  isExpired: boolean;
  editStatus: EditStatus;
}

export const sounds = () => request<Sound[]>('GET', '/api/sounds');

export const chooseVersion = (id: string, versionId: string) =>
  request<void>('PUT', `/api/sounds/${id}/version`, { versionId });

/** `base` : route du son, du spot ou du jingle. La découpe devient une version de plus. */
export const editSound = (base: string, edit: SoundEdit) =>
  request<void>('POST', `${base}/edit`, edit);

/** Forme d'onde fine de l'original. `null` : le serveur la prépare. */
export async function finePeaks(base: string): Promise<Uint8Array<ArrayBuffer> | null> {
  const response = await fetch(`${base}/peaks`);
  if (!response.ok) throw new ApiError(response.status, undefined);
  return response.status === 202 ? null : new Uint8Array(await response.arrayBuffer());
}

/** Sans valeur : le son ne périme pas. */
export const setExpiry = (id: string, expiry: LocalTime | null) =>
  request<void>('PUT', `/api/sounds/${id}/expiry`, expiry ?? {});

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

export type PlayMode = 'soft' | 'strict';

export interface Segment {
  id: string;
  showId: string;
  show: string;
  title: string;
  intro: string | null;
  author: string;
  soundId: string;
  /** Version à écouter. */
  versionId: string | null;
  durationMs: number | null;
  peaks: string | null;
  /** Heure de la station. */
  date: string;
  time: string;
  mode: PlayMode;
  toleranceMinutes: number;
  slotId: string | null;
  status: 'submitted' | 'approved' | 'scheduled' | 'rejected' | 'withdrawn' | 'expired';
  outcome: 'aired' | 'partial' | 'missed' | 'not_sent' | null;
  rejectionReason: string | null;
  canApprove: boolean;
  canEdit: boolean;
  alert: StudioAlert | null;
}

/** Changement de dernière minute signalé au studio (STU-05). */
export interface StudioAlert {
  id: string;
  change: 'added' | 'replaced' | 'withdrawn';
  label: string;
  at: string;
  appliedH24: boolean;
  appliedStudio: boolean;
  seen: boolean;
  tooLate: boolean;
}

export interface Placement {
  showId: string;
  soundId: string;
  date: string;
  time: string;
  mode: PlayMode;
  slotId: string | null;
  toleranceMinutes: number;
  title: string | null;
  intro: string | null;
  acceptConflict: boolean;
}

export interface LocalTime {
  date: string;
  time: string;
}

export interface PlacementCheck extends LocalTime {
  /** L'heure demandée n'existe pas ce jour-là. */
  shifted: boolean;
  /** Elle existe deux fois. */
  repeated: boolean;
  conflicts: (LocalTime & { label: string; durationMs: number })[];
  freeTimes: LocalTime[];
}

export interface Slot {
  id: string;
  showId: string;
  days: Weekday[];
  time: string;
  toleranceMinutes: number;
  mode: PlayMode;
  /** Prochaines dates. */
  next: string[];
  /** Son de secours, s'il y en a un. */
  fallbackSoundId: string | null;
  fallback: string | null;
}

export type Weekday =
  'monday' | 'tuesday' | 'wednesday' | 'thursday' | 'friday' | 'saturday' | 'sunday';

export const segments = () => request<Segment[]>('GET', '/api/segments');

export const checkPlacement = (placement: Placement, segmentId?: string) =>
  request<PlacementCheck>(
    'POST',
    `/api/segments/check${segmentId ? `?segmentId=${segmentId}` : ''}`,
    placement
  );

export const savePlacement = (placement: Placement, segmentId?: string) =>
  segmentId
    ? request<void>('PUT', `/api/segments/${segmentId}`, placement)
    : request<void>('POST', '/api/segments', placement);

export const setFallback = (slotId: string, soundId: string | null) =>
  request<void>('PUT', `/api/slots/${slotId}/fallback`, { soundId });

/** Une ligne du tableau de bord : la chronique, ou le rendez-vous à remplir. */
export interface DashboardLine extends LocalTime {
  showId: string;
  show: string;
  title: string | null;
  slotId: string | null;
  segmentId: string | null;
  status: Segment['status'] | null;
}

/** Bloc nul : la personne n'y a pas droit. */
export interface Dashboard {
  toProvide: DashboardLine[] | null;
  toApprove: DashboardLine[] | null;
  emptySlots: DashboardLine[] | null;
}

export interface OnAir {
  title: string | null;
  artist: string | null;
  isLive: boolean;
}

export interface OnAirService {
  ok: boolean;
  ageSeconds: number | null;
  version: string | null;
}

export interface OnAirView {
  track: {
    title: string | null;
    artist: string | null;
    listeners: number;
    ageSeconds: number;
  } | null;
  isLive: boolean | null;
  programme: { show: string | null; kind: ScheduleKind; start: string; end: string } | null;
  upcoming: {
    source: 'queue' | 'planned';
    at: string;
    title: string | null;
    artist: string | null;
    kind: 'ad_break' | 'segment' | 'fallback' | 'clock' | 'voice_track' | 'show' | null;
    show: string | null;
  }[];
  queueAgeSeconds: number | null;
  supervision: {
    azuraCast: OnAirService;
    plugin: OnAirService;
    collectionAgeSeconds: number | null;
    gapAgeSeconds: number | null;
    planSentAgeSeconds: number | null;
    planPending: boolean;
    devices: { name: string; kind: 'antenna_live' | 'encoder'; ageSeconds: number | null }[];
    /** Nul : la supervision n'a jamais tourné. */
    checkAgeSeconds: number | null;
    components: SupervisedComponent[];
    encoders: EncoderStatus[];
    /** Micro et titre annoncés par AntennaLive, s'il a parlé depuis peu. */
    desk: { micOpen: boolean; title: string | null; artist: string | null } | null;
  } | null;
  /** Réservé à qui supervise : changements et marqueurs des dernières 24 h. */
  studio: {
    alerts: StudioAlert[];
    markers: { at: string; label: string | null; device: string }[];
  } | null;
}

export interface SupervisedComponent {
  component: 'azuracast' | 'plugin' | 'disk' | 'antenna_live' | 'encoder' | 'audience';
  status: 'ok' | 'down' | 'offline';
  reason:
    | 'unreachable'
    | 'station_offline'
    | 'disk_full'
    | 'disk_unreadable'
    | 'offline'
    | 'not_streaming'
    | 'silence'
    | 'audience_off'
    | 'audience_short'
    | 'plugin_outdated'
    | null;
  /** Occupation du disque, en pourcentage. */
  value: number | null;
  ageSeconds: number;
  alerted: boolean;
}

export interface EncoderStatus {
  name: string;
  ageSeconds: number;
  online: boolean;
  streaming: boolean;
  silence: boolean;
  clipping: boolean;
  lufs: number | null;
  recording: boolean;
  standby: boolean;
  version: string;
}

export const onAirView = () => request<OnAirView>('GET', '/api/on-air');

export interface ArchiveSpan {
  start: string;
  end: string;
}

export type ArchiveCause = 'stream' | 'fallback' | 'stopped' | 'disk' | 'format';

/** Une journée d'archive. Tous les instants portent le décalage de la station. */
export interface ArchiveDay {
  date: string;
  today: string;
  end: string;
  retentionDays: number;
  /** Début de chaque heure réelle : 23 ou 25 les jours de changement d'heure. */
  hours: string[];
  files: ArchiveSpan[];
  gaps: { start: string; end: string | null; cause: ArchiveCause }[];
  windows: ArchiveSpan[];
  blocks: (ArchiveSpan & { show: string | null; kind: ScheduleKind })[];
  plays: (ArchiveSpan & {
    title: string | null;
    artist: string | null;
    kind: 'segment' | 'fallback' | 'ad_break' | 'clock' | 'voice_track' | 'show' | null;
  })[];
  markers: { at: string; label: string | null }[];
}

export const archiveDay = (date: string) =>
  request<ArchiveDay>('GET', `/api/archive/days/${encodeURIComponent(date)}`);

export const dashboard = () => request<Dashboard>('GET', '/api/dashboard');

export const onAir = () => request<OnAir>('GET', '/api/dashboard/on-air');

export interface AiringDay {
  date: string;
  aired: number;
  planned: number;
  missed: number;
}

/** La semaine en cours à la station, du lundi au dimanche. */
export interface AiringWeek {
  today: string;
  days: AiringDay[];
}

export const adActivity = () => request<AiringWeek>('GET', '/api/campaigns/activity');

export const approveSegment = (id: string, versionId: string) =>
  request<void>('POST', `/api/segments/${id}/approve`, { versionId });

export const rejectSegment = (id: string, reason: string) =>
  request<void>('POST', `/api/segments/${id}/reject`, { reason });

export const withdrawSegment = (id: string) =>
  request<void>('POST', `/api/segments/${id}/withdraw`);

export const slots = () => request<Slot[]>('GET', '/api/slots');

export const createSlot = (
  showId: string,
  slot: Pick<Slot, 'days' | 'time' | 'toleranceMinutes' | 'mode'>
) => request<void>('POST', `/api/shows/${showId}/slots`, slot);

export const removeSlot = (id: string) => request<void>('DELETE', `/api/slots/${id}`);

/** Type de ce qui passe. Donne sa couleur au créneau (UI.md). */
export type ScheduleKind = 'live' | 'recorded' | 'music';

export interface ScheduleBlock {
  time: string;
  durationMinutes: number;
  kind: ScheduleKind;
  /** Facultative pour la musique. */
  showId: string | null;
  /** Heure type, pour la musique seulement. Absente ou nulle : l'AutoDJ. */
  clockId?: string | null;
}

export interface ScheduleSlot extends ScheduleBlock {
  /** Identité du créneau, gardée d'une version à l'autre. */
  key: string;
  day: Weekday;
}

/** Une annulation ne porte ni heure, ni durée, ni émission. */
export interface ScheduleException {
  key: string;
  date: string;
  action: 'add' | 'replace' | 'cancel';
  /** Créneau remplacé ou annulé. */
  slotKey: string | null;
  time: string | null;
  durationMinutes: number | null;
  kind: ScheduleKind | null;
  showId: string | null;
  clockId?: string | null;
}

export interface ScheduleContent {
  slots: ScheduleSlot[];
  exceptions: ScheduleException[];
}

export interface PublishedSchedule extends ScheduleContent {
  number: number | null;
  publishedAt: string | null;
  shows: Record<string, string>;
}

export interface ScheduleIssue {
  type: 'overlap' | 'gap' | 'orphan' | 'inactive' | 'skipped';
  day: Weekday;
  /** Nulle : la semaine type. */
  date: string | null;
  time: string;
  durationMinutes: number;
  keys: string[];
}

/** L'état modifié. Une écriture sur un autre état est refusée. */
export interface ScheduleToken {
  versionId: string | null;
  revision: number;
}

export interface ScheduleDraft extends ScheduleToken, ScheduleContent {
  isDraft: boolean;
  issues: ScheduleIssue[];
  shows: Record<string, string>;
}

export interface Change<T> {
  before: T | null;
  after: T | null;
}

/** Une chronique (titre) ou un rendez-vous dont l'émission autour change. */
export interface ScheduleImpact {
  showId: string;
  title: string | null;
  day: Weekday | null;
  date: string | null;
  time: string;
  before: Pick<ScheduleBlock, 'kind' | 'showId'> | null;
  after: Pick<ScheduleBlock, 'kind' | 'showId'> | null;
}

export interface SchedulePreview {
  draft: ScheduleDraft;
  slots: Change<ScheduleSlot>[];
  exceptions: Change<ScheduleException>[];
  impacts: ScheduleImpact[];
  shows: Record<string, string>;
  replacements: Replacement[];
  bookings: Booking[];
}

export interface ScheduleVersion {
  id: string;
  number: number;
  publishedAt: string;
  author: string;
  isCurrent: boolean;
}

const token = ({ versionId, revision }: ScheduleToken) => ({ versionId, revision });

export const publishedSchedule = () => request<PublishedSchedule>('GET', '/api/schedule');

export const scheduleDraft = () => request<ScheduleDraft>('GET', '/api/schedule/draft');

export const saveSchedule = (state: ScheduleToken, content: ScheduleContent) =>
  request<ScheduleDraft>('PUT', '/api/schedule/draft', { ...token(state), ...content });

export const discardSchedule = (state: ScheduleToken) =>
  request<void>('POST', '/api/schedule/draft/discard', token(state));

export const previewSchedule = () => request<SchedulePreview>('GET', '/api/schedule/draft/preview');

export const publishSchedule = (state: ScheduleToken, confirmGaps: boolean) =>
  request<void>('POST', '/api/schedule/draft/publish', { ...token(state), confirmGaps });

export const scheduleVersions = () => request<ScheduleVersion[]>('GET', '/api/schedule/versions');

export const restoreSchedule = (id: string, state: ScheduleToken) =>
  request<void>('POST', `/api/schedule/versions/${id}/restore`, token(state));

export type RundownLineType = 'sound' | 'mic' | 'title' | 'ad_break' | 'note';

export interface RundownSlot {
  date: string;
  blockKey: string;
  showId: string;
  kind: ScheduleKind;
  start: string;
  end: string;
  prepared: boolean;
  /** Le créneau n'est plus dans la grille publiée. */
  orphan: boolean;
}

export interface RundownListed {
  slot: RundownSlot;
  show: string;
  canWrite: boolean;
}

export interface RundownLine {
  id: string;
  type: RundownLineType;
  label: string;
  artist: string | null;
  durationSeconds: number;
  fixedTime: string | null;
  toCut: boolean;
  audioAssetId: string | null;
  version: number;
  lockedById: string | null;
  lockedBy: string | null;
  start: string;
  end: string;
  /** Positif : en retard sur l'heure imposée. */
  driftSeconds: number | null;
  tooLate: boolean;
  /** Écran : dernier instant où il peut commencer. */
  latestStart: string | null;
}

export interface RundownSheet {
  sheet: {
    slot: RundownSlot;
    lines: RundownLine[];
    computedEnd: string;
    driftSeconds: number;
  };
  show: string;
  canWrite: boolean;
  sounds: { id: string; title: string; durationSeconds: number; kind: string }[];
}

/** Ce qu'on saisit sur une ligne. */
export interface RundownContent {
  type: RundownLineType;
  label: string;
  artist: string | null;
  durationSeconds: number;
  fixedTime: string | null;
  toCut: boolean;
  audioAssetId: string | null;
}

export const rundownSlots = () => request<RundownListed[]>('GET', '/api/rundowns');

const rundownPath = (date: string, blockKey: string) => `/api/rundowns/${date}/${blockKey}`;
const linePath = (id: string) => `/api/rundowns/lines/${id}`;

export const rundownSheet = (date: string, blockKey: string) =>
  request<RundownSheet>('GET', rundownPath(date, blockKey));

export const openRundown = (date: string, blockKey: string) =>
  request<void>('POST', rundownPath(date, blockKey));

export const addRundownLine = (date: string, blockKey: string, line: RundownContent) =>
  request<{ id: string }>('POST', `${rundownPath(date, blockKey)}/lines`, { line });

export const updateRundownLine = (id: string, version: number, line: RundownContent) =>
  request<void>('PUT', linePath(id), { version, line });

export const removeRundownLine = (id: string) => request<void>('DELETE', linePath(id));

export const restoreRundownLine = (id: string) => request<void>('POST', `${linePath(id)}/restore`);

export const moveRundownLine = (id: string, afterId: string | null) =>
  request<void>('POST', `${linePath(id)}/move`, { afterId });

export const lockRundownLine = (id: string) => request<void>('POST', `${linePath(id)}/lock`);

export const unlockRundownLine = (id: string) => request<void>('DELETE', `${linePath(id)}/lock`);

export type AdSector = 'alcohol' | 'credit' | 'gambling' | 'automotive' | 'health' | 'other';

export interface AdvertiserSheet {
  name: string;
  sector: AdSector;
  contact: string | null;
  externalRef: string | null;
}

export interface Advertiser extends AdvertiserSheet {
  id: string;
  campaigns: number;
}

export interface CampaignWindow {
  days: Weekday[];
  start: string;
  end: string;
  weight: number;
}

export interface CampaignSheet {
  advertiserId: string;
  name: string;
  startDate: string;
  endDate: string;
  plannedAirings: number;
  priority: number;
  externalRef: string | null;
  windows: CampaignWindow[];
}

export type CampaignStatus = 'draft' | 'approved' | 'paused' | 'cancelled' | 'closed';
export type CampaignPhase = CampaignStatus | 'running' | 'ended';

export interface CampaignSummary {
  id: string;
  advertiserId: string;
  advertiser: string;
  name: string;
  startDate: string;
  endDate: string;
  plannedAirings: number;
  priority: number;
  status: CampaignStatus;
  phase: CampaignPhase;
  pendingSpots: number;
  approvedSpots: number;
}

export interface Spot {
  id: string;
  soundId: string;
  title: string;
  soundStatus: Sound['status'];
  rejection: Sound['rejection'];
  durationMs: number | null;
  weight: number;
  validFrom: string | null;
  validUntil: string | null;
  status: 'pending' | 'approved' | 'rejected';
  rejectionReason: string | null;
  versionId: string | null;
  versions: SoundVersion[];
  warnings: SoundWarning[];
  canApprove: boolean;
  editStatus: EditStatus;
}

export interface Campaign {
  summary: CampaignSummary;
  externalRef: string | null;
  revision: number;
  windows: CampaignWindow[];
  spots: Spot[];
  canEdit: boolean;
  canApprove: boolean;
  /** Mention que les spots du secteur doivent comporter. */
  mention: string | null;
  /** Écrans encore utilisables. Nul : campagne terminée ou annulée. */
  capacity: number | null;
  /** Nul : jamais validée, donc rien de placé. */
  placement: AdPlacement | null;
}

export type PlacementReason =
  | 'jingle'
  | 'overlap'
  | 'frozen'
  | 'window'
  | 'sector'
  | 'no_spot'
  | 'too_long'
  | 'used'
  | 'advertiser'
  | 'competitor'
  | 'full'
  | 'excluded';

/** Refus d’un spot à la main. */
export type ManualReason =
  Exclude<PlacementReason, 'frozen' | 'used' | 'excluded'> | 'campaign' | 'quota';

export interface AdCandidate {
  spotId: string;
  campaignId: string;
  campaign: string;
  advertiser: string;
  spot: string;
  durationMs: number;
  /** Nul : le spot peut aller dans l’écran. */
  reason: ManualReason | null;
}

export interface AdPlacement {
  /** Prouvés, assez longs pour compter. */
  aired: number;
  /** Manqués ou coupés trop tôt, pas encore rattrapés. */
  missed: number;
  /** Manqués dont le remplaçant est prouvé. */
  madeGood: number;
  /** Rattrapages placés, pas encore prouvés. */
  rescheduled: number;
  /** L’heure de l’écran est passée, la preuve n’est pas encore là. */
  awaiting: number;
  upcoming: number;
  missing: number;
  /** Écrans refusés, par motif. */
  reasons: Partial<Record<PlacementReason, number>>;
  /** Dernier jour placé. */
  until: string;
  isPending: boolean;
}

export interface PlannedBreak {
  id: string;
  name: string;
  /** Heure de la station. */
  dueAt: string;
  mode: 'soft' | 'strict';
  maxSeconds: number;
  /** Jingles compris. 0 : écran vide, pas diffusé. */
  filledMs: number;
  issue: 'jingle' | 'overlap' | null;
  isFrozen: boolean;
  spots: {
    campaignId: string;
    campaign: string;
    advertiser: string;
    spot: string;
    durationMs: number;
    /** « planned » ne prouve rien, « cancelled » : retiré, « excluded » : retiré à la main. */
    status: 'planned' | 'cancelled' | 'aired' | 'missed' | 'made_good' | 'excluded';
    /** Rattrape un passage manqué. */
    isMakeGood: boolean;
    /** Placé à la main : l’automate ne le déplace pas. */
    isManual: boolean;
  }[];
}

export interface AdPlan {
  date: string;
  until: string;
  isPending: boolean;
  breaks: PlannedBreak[];
}

export const advertisers = () => request<Advertiser[]>('GET', '/api/advertisers');

export const saveAdvertiser = (id: string | null, sheet: AdvertiserSheet) =>
  id
    ? request<void>('PUT', `/api/advertisers/${id}`, sheet)
    : request<void>('POST', '/api/advertisers', sheet);

export const deleteAdvertiser = (id: string) => request<void>('DELETE', `/api/advertisers/${id}`);

export const campaigns = () => request<CampaignSummary[]>('GET', '/api/campaigns');

export const campaign = (id: string) => request<Campaign>('GET', `/api/campaigns/${id}`);

export interface ProofAiring {
  id: string;
  /** Nul : le journal ne désigne plus le passage. */
  at: string | null;
  spot: string;
  isLive: boolean | null;
  /** Connectés au moment du passage, pas une audience mesurée. Nul : non disponible. */
  listeners: number | null;
  hasExtract: boolean;
}

export interface Adjustment {
  number: number;
  kind: 'late_proof' | 'withdrawal';
  at: string;
  /** Heure du passage ajouté ou retiré. */
  airing: string | null;
  spot: string;
  reason: string | null;
}

export interface Closure {
  id: string;
  closedAt: string;
  canAdjust: boolean;
  adjustments: Adjustment[];
}

export interface Proof {
  isFinal: boolean;
  canExtract: boolean;
  canClose: boolean;
  /** Nul : campagne non close. */
  closure: Closure | null;
  airings: ProofAiring[];
}

export const campaignProof = (id: string) => request<Proof>('GET', `/api/campaigns/${id}/proof`);

export const closeCampaign = (id: string) =>
  request<void>('POST', `/api/campaigns/${id}/closure`, {});

export const withdrawAiring = (id: string, airingId: string, reason: string) =>
  request<void>('POST', `/api/campaigns/${id}/closure/adjustments`, { airingId, reason });

export interface ApiKey {
  id: string;
  name: string;
  isRevoked: boolean;
  createdAt: string;
  lastUsedAt: string | null;
}

export const apiKeys = () => request<ApiKey[]>('GET', '/api/api-keys');

export const createApiKey = (name: string) =>
  request<{ id: string; key: string }>('POST', '/api/api-keys', { name });

export const revokeApiKey = (id: string) => request<void>('DELETE', `/api/api-keys/${id}`);

export const createCampaign = (sheet: CampaignSheet) =>
  request<{ id: string }>('POST', '/api/campaigns', sheet);

export const updateCampaign = (id: string, sheet: CampaignSheet) =>
  request<void>('PUT', `/api/campaigns/${id}`, sheet);

export const approveCampaign = (id: string, revision: number) =>
  request<void>('POST', `/api/campaigns/${id}/approve`, { revision });

export const moveCampaign = (id: string, verb: 'pause' | 'resume' | 'cancel') =>
  request<void>('POST', `/api/campaigns/${id}/${verb}`);

export const deleteCampaign = (id: string) => request<void>('DELETE', `/api/campaigns/${id}`);

export const updateSpot = (
  campaignId: string,
  id: string,
  change: Pick<Spot, 'weight' | 'validFrom' | 'validUntil'>
) => request<void>('PUT', `/api/campaigns/${campaignId}/spots/${id}`, change);

export const chooseSpotVersion = (campaignId: string, id: string, versionId: string) =>
  request<void>('PUT', `/api/campaigns/${campaignId}/spots/${id}/version`, { versionId });

export const approveSpot = (
  campaignId: string,
  id: string,
  versionId: string,
  mentionConfirmed = false
) =>
  request<void>('POST', `/api/campaigns/${campaignId}/spots/${id}/approve`, {
    versionId,
    mentionConfirmed
  });

export const rejectSpot = (campaignId: string, id: string, reason: string) =>
  request<void>('POST', `/api/campaigns/${campaignId}/spots/${id}/reject`, { reason });

export const deleteSpot = (campaignId: string, id: string) =>
  request<void>('DELETE', `/api/campaigns/${campaignId}/spots/${id}`);

export const campaignCapacity = (sheet: CampaignSheet, campaignId?: string) =>
  request<{ available: number }>(
    'POST',
    `/api/campaigns/capacity${campaignId ? `?campaignId=${campaignId}` : ''}`,
    sheet
  );

export interface AdBreakSheet {
  name: string;
  days: Weekday[];
  time: string;
  mode: 'soft' | 'strict';
  toleranceMinutes: number;
  maxSeconds: number;
  openingJingleId: string;
  closingJingleId: string;
  isActive: boolean;
}

export interface AdBreak extends AdBreakSheet {
  id: string;
}

export interface Jingle {
  id: string;
  title: string;
  status: Sound['status'];
  rejection: Sound['rejection'];
  durationMs: number | null;
  versionId: string | null;
  versions: SoundVersion[];
  warnings: SoundWarning[];
  inUse: boolean;
  editStatus: EditStatus;
}

export interface ForbiddenWindow {
  days: Weekday[];
  start: string;
  end: string;
}

export interface SectorRule {
  sector: AdSector;
  windows: ForbiddenWindow[];
  mention: string | null;
  needsConfirmation: boolean;
  confirmedAt: string | null;
  confirmedBy: string | null;
}

export const adBreaks = () => request<AdBreak[]>('GET', '/api/ad-breaks');

/** Sans date : aujourd’hui à la station. */
export const adPlan = (date: string | null) =>
  request<AdPlan>('GET', `/api/ad-breaks/plan${date ? `?date=${encodeURIComponent(date)}` : ''}`);

export const saveAdBreak = (id: string | null, sheet: AdBreakSheet) =>
  id
    ? request<void>('PUT', `/api/ad-breaks/${id}`, sheet)
    : request<void>('POST', '/api/ad-breaks', sheet);

const occurrence = (id: string) => `/api/ad-breaks/occurrences/${id}`;

export const adCandidates = (screenId: string) =>
  request<AdCandidate[]>('GET', `${occurrence(screenId)}/candidates`);

export const placeSpot = (screenId: string, spotId: string) =>
  request<void>('POST', `${occurrence(screenId)}/spots`, { spotId });

export const excludeSpot = (screenId: string, campaignId: string) =>
  request<void>('DELETE', `${occurrence(screenId)}/spots/${campaignId}`);

export const deleteAdBreak = (id: string) => request<void>('DELETE', `/api/ad-breaks/${id}`);

export const jingles = () => request<Jingle[]>('GET', '/api/jingles');

export const chooseJingleVersion = (id: string, versionId: string) =>
  request<void>('PUT', `/api/jingles/${id}/version`, { versionId });

export const deleteJingle = (id: string) => request<void>('DELETE', `/api/jingles/${id}`);

export const adRules = () => request<SectorRule[]>('GET', '/api/ad-rules');

export const saveAdRule = (
  sector: AdSector,
  rule: { windows: ForbiddenWindow[]; mention: string | null }
) => request<void>('PUT', `/api/ad-rules/${sector}`, rule);

export const confirmAdRule = (sector: AdSector) =>
  request<void>('POST', `/api/ad-rules/${sector}/confirm`);

export type MontageStatus =
  'open' | 'assigned' | 'delivered' | 'returned' | 'accepted' | 'cancelled';

export interface MontageComment {
  id: string;
  versionId: string;
  positionMs: number | null;
  text: string;
  author: string;
  created: LocalTime;
  mine: boolean;
}

export interface MontageTask {
  id: string;
  soundId: string;
  showId: string;
  show: string;
  title: string;
  status: MontageStatus;
  /** Ma place : `offered` à prendre, `past` acceptée, sans son. */
  seat: 'manager' | 'editor' | 'offered' | 'past';
  due: LocalTime;
  isOverdue: boolean;
  requester: string;
  editorId: string | null;
  editor: string | null;
  instructions: string | null;
  returnReason: string | null;
  renderStatus: 'processing' | 'failed' | null;
  renderError: Sound['rejection'];
  source: SoundVersion | null;
  draft: SoundVersion | null;
  delivered: SoundVersion[];
  comments: MontageComment[];
  canWork: boolean;
  canTake: boolean;
  canRelease: boolean;
  canManage: boolean;
}

export interface MontageEditor {
  id: string;
  name: string;
}

export interface MontageOrder extends LocalTime {
  /** `null` : ouverte à tous les monteurs. */
  editorId: string | null;
  instructions: string;
}

export const montageTasks = () => request<MontageTask[]>('GET', '/api/montage');

export const montageEditors = (showId: string) =>
  request<MontageEditor[]>('GET', `/api/montage/editors?showId=${showId}`);

export const requestMontage = (soundId: string, order: MontageOrder) =>
  request<{ id: string }>('POST', '/api/montage', { soundId, ...order });

export const updateMontage = (id: string, order: MontageOrder) =>
  request<void>('PUT', `/api/montage/${id}`, order);

export const montageAction = (id: string, action: 'take' | 'release' | 'cancel') =>
  request<void>('POST', `/api/montage/${id}/${action}`);

export const deliverMontage = (id: string, versionId: string) =>
  request<void>('POST', `/api/montage/${id}/deliver`, { versionId });

export const acceptMontage = (id: string, versionId: string) =>
  request<void>('POST', `/api/montage/${id}/accept`, { versionId });

export const returnMontage = (id: string, versionId: string, reason: string) =>
  request<void>('POST', `/api/montage/${id}/return`, { versionId, reason });

export const addMontageComment = (
  id: string,
  comment: { versionId: string; positionMs: number | null; text: string }
) => request<{ id: string }>('POST', `/api/montage/${id}/comments`, comment);

export const removeMontageComment = (id: string, commentId: string) =>
  request<void>('DELETE', `/api/montage/${id}/comments/${commentId}`);

export type ReplacementStatus =
  | 'proposed'
  | 'accepted'
  | 'approved'
  | 'declined'
  | 'rejected'
  | 'cancelled'
  | 'expired'
  | 'lapsed';

/** `start` et `end` sont à l'heure de la station. */
export interface Replacement {
  id: string;
  showId: string;
  show: string;
  date: string;
  slotKey: string;
  start: string;
  end: string;
  absentId: string;
  absent: string;
  substituteId: string;
  substitute: string;
  status: ReplacementStatus;
}

export interface Shift {
  showId: string;
  show: string;
  date: string;
  slotKey: string;
  start: string;
  end: string;
  absent: boolean;
  replacement: Replacement | null;
}

export interface Absence {
  id: string;
  userId: string;
  name: string;
  from: string;
  to: string;
}

export interface Availability {
  id: string;
  days: Weekday[];
  from: string;
  to: string;
}

export interface Planning {
  manages: boolean;
  availabilities: Availability[];
  absences: Absence[];
  team: Absence[];
  shifts: Shift[];
  requests: Replacement[];
  followed: Replacement[];
  people: { id: string; name: string }[];
}

export interface Candidate {
  id: string;
  name: string;
  available: boolean;
}

export interface Booking {
  id: string;
  name: string;
  start: string;
  end: string;
  reason: string;
  conflict: boolean;
  canCancel: boolean;
}

export interface Studio {
  canBook: boolean;
  bookings: Booking[];
}

type ShiftRef = Pick<Shift, 'showId' | 'date' | 'slotKey'>;

export const planning = () => request<Planning>('GET', '/api/planning');

export const addAvailability = (days: Weekday[], from: string, to: string) =>
  request<void>('POST', '/api/planning/availabilities', { days, from, to });

export const removeAvailability = (id: string) =>
  request<void>('DELETE', `/api/planning/availabilities/${id}`);

export const addAbsence = (from: string, to: string, userId: string | null) =>
  request<void>('POST', '/api/planning/absences', { from, to, userId });

export const removeAbsence = (id: string) =>
  request<void>('DELETE', `/api/planning/absences/${id}`);

export const candidates = ({ showId, date, slotKey }: ShiftRef) =>
  request<Candidate[]>(
    'GET',
    `/api/planning/candidates?showId=${showId}&date=${date}&slotKey=${slotKey}`
  );

export const requestReplacement = ({ showId, date, slotKey }: ShiftRef, substituteId: string) =>
  request<void>('POST', '/api/planning/replacements', { showId, date, slotKey, substituteId });

export const answerReplacement = (id: string, accept: boolean) =>
  request<void>('POST', `/api/planning/replacements/${id}/answer`, { accept });

export const decideReplacement = (id: string, approve: boolean) =>
  request<void>('POST', `/api/planning/replacements/${id}/decision`, { approve });

export const cancelReplacement = (id: string) =>
  request<void>('DELETE', `/api/planning/replacements/${id}`);

export const studio = () => request<Studio>('GET', '/api/studio-bookings');

export const bookStudio = (date: string, from: string, to: string, reason: string) =>
  request<void>('POST', '/api/studio-bookings', { date, from, to, reason });

export const cancelBooking = (id: string) => request<void>('DELETE', `/api/studio-bookings/${id}`);

export const calendarFeed = () => request<{ issuedAt: string | null }>('GET', '/api/calendar-feed');

export const issueCalendarFeed = () => request<{ url: string }>('POST', '/api/calendar-feed');

export const revokeCalendarFeed = () => request<void>('DELETE', '/api/calendar-feed');

export interface VoiceTrackPlacement {
  soundId: string;
  date: string;
  time: string;
  validTo: string;
  days: Weekday[];
  /** Enchaînement (VT-03) : les deux titres, ou aucun. */
  previousTrackId: string | null;
  nextTrackId: string | null;
  /** Calage de la voix (VT-04). Nul : les trois sons à la suite. */
  mix: VoiceMix | null;
}

/** En millisecondes, relatif à la sortie du titre précédent et à la fin de la voix. */
export interface VoiceMix {
  voiceLeadMs: number;
  nextLeadMs: number;
  musicDuckDb: number;
}

export interface VoiceTrackCheck {
  scheduledLive: boolean;
  delaysAds: boolean;
}

export interface VoiceTrack extends Omit<VoiceTrackPlacement, 'previousTrackId' | 'nextTrackId'> {
  id: string;
  versionId: string;
  title: string;
  cancelledAt: string | null;
  lastOutcome: string | null;
  canCancel: boolean;
  previousSong: string | null;
  nextSong: string | null;
  /** Pourquoi le prochain passage est écarté du plan. */
  issue: string | null;
}

export const checkVoiceTrack = (placement: VoiceTrackPlacement) =>
  request<VoiceTrackCheck>('POST', '/api/voice-tracks/check', placement);

export const scheduleVoiceTrack = (placement: VoiceTrackPlacement) =>
  request<void>('POST', '/api/voice-tracks', placement);

export const cancelVoiceTrack = (id: string) => request<void>('DELETE', `/api/voice-tracks/${id}`);

export const voiceTracks = () =>
  request<{ items: VoiceTrack[]; canChain: boolean }>('GET', '/api/voice-tracks');
