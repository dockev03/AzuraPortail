import type { Session } from '#lib/api.ts';
import { type MessageKey, t } from '#lib/i18n/index.ts';
import { hasPlanning } from '#lib/planning.ts';

export interface NavItem {
  path:
    | '/'
    | '/sounds'
    | '/segments'
    | '/voice-tracks'
    | '/prepared-shows'
    | '/recorded-shows'
    | '/montage'
    | '/schedule'
    | '/planning'
    | '/studio'
    | '/rundowns'
    | '/library'
    | '/on-air'
    | '/archive'
    | '/statistics'
    | '/reports'
    | '/air-log'
    | '/campaigns'
    | '/advertisers'
    | '/ad-breaks'
    | '/ad-rules'
    | '/notifications'
    | '/security'
    | '/accounts'
    | '/shows'
    | '/devices'
    | '/keys'
    | '/audit'
    | '/settings/station'
    | '/settings/setup';
  label: MessageKey;
  /** Libellé de la barre du bas, quand le nom complet n'y tient pas. */
  short?: MessageKey;
}

/**
 * Pour `resolve`, dont le typage ne suit plus au-delà de 25 adresses réunies : on lui en présente une
 * seule. Les adresses restent contrôlées par `NavItem`.
 */
export const route = (path: NavItem['path']) => path as '/';

const home: NavItem = { path: '/', label: 'nav.home' };
const inbox: NavItem = { path: '/notifications', label: 'home.notifications' };
const security: NavItem = { path: '/security', label: 'home.security', short: 'nav.security' };
const sounds: NavItem = { path: '/sounds', label: 'sounds.heading' };
const segments: NavItem = { path: '/segments', label: 'segments.heading' };
const voiceTracks: NavItem = { path: '/voice-tracks', label: 'voice_track.heading' };
const preparedShows: NavItem = { path: '/prepared-shows', label: 'prepared.heading' };
const recordedShows: NavItem = { path: '/recorded-shows', label: 'recorded.heading' };
const montage: NavItem = { path: '/montage', label: 'montage.heading' };
const schedule: NavItem = { path: '/schedule', label: 'schedule.heading' };
const planning: NavItem = { path: '/planning', label: 'planning.heading' };
const studio: NavItem = { path: '/studio', label: 'studio.heading' };
const rundowns: NavItem = { path: '/rundowns', label: 'rundown.heading' };
const library: NavItem = { path: '/library', label: 'library.heading' };
const onAir: NavItem = { path: '/on-air', label: 'on_air.heading' };
const archive: NavItem = { path: '/archive', label: 'archive.heading' };
const statistics: NavItem = { path: '/statistics', label: 'statistics.heading' };
const reports: NavItem = { path: '/reports', label: 'reports.heading' };
const airLog: NavItem = { path: '/air-log', label: 'airlog.heading' };
const ads: NavItem[] = [
  { path: '/campaigns', label: 'campaigns.heading' },
  { path: '/advertisers', label: 'advertisers.heading' },
  { path: '/ad-breaks', label: 'ad_breaks.heading' },
  { path: '/ad-rules', label: 'ad_rules.heading' }
];
const admin: NavItem[] = [
  { path: '/accounts', label: 'accounts.heading' },
  { path: '/shows', label: 'shows.heading' },
  { path: '/devices', label: 'devices.heading' },
  { path: '/keys', label: 'api_keys.heading' },
  { path: '/audit', label: 'audit.heading' },
  { path: '/settings/station', label: 'station.heading' },
  { path: '/settings/setup', label: 'setup.heading' }
];

export const isAdmin = (session: Session) =>
  !session.otpSetupRequired && session.roles.some((grant) => grant.role === 'admin');

/** Seul un droit sur toute la station permet de publier la grille. */
export const canPublishSchedule = (session: Session) =>
  !session.otpSetupRequired &&
  session.roles.some(
    (grant) => grant.showId === null && ['station_manager', 'admin'].includes(grant.role)
  );

/** Rôles qui déposent ou écoutent des sons. */
const hasSounds = (session: Session) =>
  session.roles.some((grant) =>
    ['contributor', 'host', 'station_manager', 'admin'].includes(grant.role)
  );

/** Rôles qui confient un montage ou en font un (CHR-09). */
const hasMontage = (session: Session) =>
  hasSounds(session) || session.roles.some((grant) => grant.role === 'editor');

/** Rôles qui lisent ou préparent un conducteur (SECURITY.md). */
const hasRundowns = (session: Session) =>
  session.roles.some((grant) =>
    ['contributor', 'host', 'music_programmer', 'station_manager', 'admin'].includes(grant.role)
  );

/** Bibliothèque : lue quelle que soit la portée du rôle, modifiée pour toute la station seulement. */
export const libraryRights = (session: Session) => ({
  read:
    !session.otpSetupRequired &&
    session.roles.some((grant) =>
      ['host', 'music_programmer', 'station_manager', 'admin'].includes(grant.role)
    )
});

/** Rôles qui écoutent l'archive, en tout ou en partie. */
export const hasArchive = (session: Session) => !session.otpSetupRequired && hasSounds(session);

/** Statistiques : l'animateur pour ses émissions, le responsable et l'admin pour tout. */
export const hasStatistics = (session: Session) =>
  !session.otpSetupRequired &&
  session.roles.some((grant) => ['host', 'station_manager', 'admin'].includes(grant.role));

/** Relevé des titres : droit sur toute la station seulement. */
export const hasAirLog = (session: Session) =>
  !session.otpSetupRequired &&
  session.roles.some(
    (grant) =>
      grant.showId === null && ['music_programmer', 'station_manager', 'admin'].includes(grant.role)
  );

/** Droits publicité : toujours pour toute la station. */
export const adRights = (session: Session) => {
  const has = (roles: string[]) =>
    !session.otpSetupRequired &&
    session.roles.some((grant) => grant.showId === null && roles.includes(grant.role));
  return {
    read: has(['sales', 'station_manager', 'admin']),
    write: has(['sales', 'admin'])
  };
};

/** Le menu masque ce que l'API refuserait : elle reste seule juge. */
export function navItems(session: Session): NavItem[] {
  if (session.otpSetupRequired) return [home, security];
  return [
    home,
    ...(hasSounds(session) ? [sounds, segments, voiceTracks, recordedShows] : []),
    // Ceux qui lisent la bibliothèque peuvent avoir un créneau à préparer (VT-06).
    ...(libraryRights(session).read ? [preparedShows] : []),
    ...(hasMontage(session) ? [montage] : []),
    schedule,
    ...(hasPlanning(session) ? [planning] : []),
    studio,
    ...(hasRundowns(session) ? [rundowns] : []),
    ...(libraryRights(session).read ? [library] : []),
    onAir,
    ...(hasArchive(session) ? [archive] : []),
    ...(hasStatistics(session) ? [statistics, reports] : []),
    ...(hasAirLog(session) ? [airLog] : []),
    ...(adRights(session).read ? ads : []),
    inbox,
    security,
    ...(isAdmin(session) ? admin : [])
  ];
}

/** Barre du bas : trois entrées, la quatrième étant « Plus ». */
export function mobileNav(items: NavItem[]) {
  return { bar: items.slice(0, 3), more: items.slice(3) };
}

export type NavSection = 'antenna' | 'production' | 'ads' | 'admin';

export interface NavGroup {
  /** `null` : l'accueil, sans titre. */
  section: NavSection | null;
  items: NavItem[];
}

const sections: Record<NavSection, NavItem['path'][]> = {
  antenna: [
    '/schedule',
    '/planning',
    '/studio',
    '/rundowns',
    '/on-air',
    '/archive',
    '/statistics',
    '/reports',
    '/air-log'
  ],
  production: [
    '/sounds',
    '/segments',
    '/voice-tracks',
    '/prepared-shows',
    '/recorded-shows',
    '/montage',
    '/library'
  ],
  ads: ads.map((item) => item.path),
  admin: ['/notifications', '/security', ...admin.map((item) => item.path)]
};

/** Les entrées permises, rangées par rubrique. Une rubrique vide n'apparaît pas. */
export function navGroups(items: NavItem[]): NavGroup[] {
  const named = (Object.keys(sections) as NavSection[]).map((section) => ({
    section,
    items: items.filter((item) => sections[section].includes(item.path))
  }));
  return [{ section: null, items: items.filter((item) => item.path === '/') }, ...named].filter(
    (group) => group.items.length > 0
  );
}

/** Raccourcis de l'accueil : les pages les plus ouvertes, parmi celles permises. */
const shortcuts: NavItem['path'][] = ['/', '/segments', '/schedule', '/statistics'];

/**
 * Le rail : une entrée par rubrique, qui mène à sa première page. « Compte et réglages » n'y est
 * que pour qui a des réglages : notifications et sécurité sont déjà dans la barre du haut.
 */
export const railGroups = (items: NavItem[]) =>
  navGroups(items).filter(
    (group) =>
      group.section !== 'admin' || group.items.some((item) => item !== inbox && item !== security)
  );

/** Les onglets de la page ouverte : sa rubrique, ou les raccourcis sur l'accueil. */
export function tabItems(items: NavItem[], current: NavItem | undefined): NavItem[] {
  if (!current) return [];
  if (current.path === '/') return items.filter((item) => shortcuts.includes(item.path));
  return navGroups(items).find((group) => group.items.includes(current))?.items ?? [];
}

/** Sans accents ni majuscules : « bibliotheque » trouve « Bibliothèque ». */
const fold = (text: string) => text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();

/** Les pages dont le nom contient chacun des mots cherchés. */
export function searchPages(items: NavItem[], query: string): NavItem[] {
  const words = fold(query).split(/\s+/).filter(Boolean);
  return items.filter((item) => words.every((word) => fold(t(item.label)).includes(word)));
}
