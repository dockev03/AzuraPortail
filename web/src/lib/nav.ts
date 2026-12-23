import type { Session } from '#lib/api.ts';
import type { MessageKey } from '#lib/i18n/index.ts';

export interface NavItem {
  path:
    | '/'
    | '/notifications'
    | '/security'
    | '/accounts'
    | '/shows'
    | '/devices'
    | '/audit'
    | '/settings/station';
  label: MessageKey;
  /** Libellé de la barre du bas, quand le nom complet n'y tient pas. */
  short?: MessageKey;
}

const home: NavItem = { path: '/', label: 'nav.home' };
const inbox: NavItem = { path: '/notifications', label: 'home.notifications' };
const security: NavItem = { path: '/security', label: 'home.security', short: 'nav.security' };
const admin: NavItem[] = [
  { path: '/accounts', label: 'accounts.heading' },
  { path: '/shows', label: 'shows.heading' },
  { path: '/devices', label: 'devices.heading' },
  { path: '/audit', label: 'audit.heading' },
  { path: '/settings/station', label: 'station.heading' }
];

export const isAdmin = (session: Session) =>
  !session.otpSetupRequired && session.roles.some((grant) => grant.role === 'admin');

/** Le menu masque ce que l'API refuserait : elle reste seule juge. */
export function navItems(session: Session): NavItem[] {
  if (session.otpSetupRequired) return [home, security];
  return [home, inbox, security, ...(isAdmin(session) ? admin : [])];
}

/** Barre du bas : trois entrées, la quatrième étant « Plus ». */
export function mobileNav(items: NavItem[]) {
  const main = [home.path, inbox.path, security.path] as string[];
  return {
    bar: items.filter((item) => main.includes(item.path)),
    more: items.filter((item) => !main.includes(item.path))
  };
}
