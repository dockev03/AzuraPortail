import { describe, expect, it } from 'vitest';
import type { Session } from '#lib/api.ts';
import {
  adRights,
  canPublishSchedule,
  mobileNav,
  navGroups,
  navItems,
  railGroups,
  searchPages,
  tabItems
} from './nav.ts';

const session = (roles: Session['roles'], otpSetupRequired = false): Session => ({
  userId: 'u',
  email: 'u@example.test',
  name: 'Test',
  roles,
  otpSetupRequired,
  otpPending: false,
  csrfToken: 't'
});

const paths = (value: Session) => navItems(value).map((item) => item.path);

describe('menu selon le rôle', () => {
  it('sans rôle admin, aucune page d’administration', () => {
    expect(paths(session([{ role: 'contributor', showId: null }]))).toEqual([
      '/',
      '/sounds',
      '/segments',
      '/voice-tracks',
      '/recorded-shows',
      '/montage',
      '/schedule',
      '/studio',
      '/rundowns',
      '/on-air',
      '/archive',
      '/notifications',
      '/security'
    ]);
  });

  it('l’admin voit les comptes et les émissions', () => {
    expect(paths(session([{ role: 'admin', showId: null }]))).toEqual(
      expect.arrayContaining(['/accounts', '/shows', '/settings/station', '/settings/setup'])
    );
  });

  it('tant que la double authentification manque, seuls l’accueil et la sécurité restent', () => {
    expect(paths(session([{ role: 'admin', showId: null }], true))).toEqual(['/', '/security']);
  });

  it('les sons ne sont proposés qu’aux rôles qui en déposent ou en écoutent', () => {
    expect(paths(session([{ role: 'sales', showId: null }]))).not.toContain('/sounds');
  });

  it('le monteur a le montage, sans les sons', () => {
    const menu = paths(session([{ role: 'editor', showId: null }]));
    expect(menu).toContain('/montage');
    expect(menu).not.toContain('/sounds');
  });

  it('l’archive suit les rôles qui peuvent l’écouter', () => {
    for (const role of ['sales', 'editor', 'music_programmer'] as const) {
      expect(paths(session([{ role, showId: null }]))).not.toContain('/archive');
    }
    expect(paths(session([{ role: 'host', showId: 's' }]))).toContain('/archive');
  });

  it('la publicité est réservée au commercial, au responsable d’antenne et à l’admin', () => {
    for (const role of ['sales', 'station_manager', 'admin'] as const) {
      expect(paths(session([{ role, showId: null }]))).toContain('/campaigns');
    }
    expect(paths(session([{ role: 'host', showId: null }]))).not.toContain('/campaigns');
    expect(adRights(session([{ role: 'station_manager', showId: null }])).write).toBe(false);
  });

  it('le conducteur n’est pas proposé au monteur ni au commercial', () => {
    expect(paths(session([{ role: 'editor', showId: null }]))).not.toContain('/rundowns');
    expect(paths(session([{ role: 'sales', showId: null }]))).not.toContain('/rundowns');
  });

  it('la grille se modifie avec un droit sur toute la station', () => {
    expect(canPublishSchedule(session([{ role: 'station_manager', showId: null }]))).toBe(true);
    expect(canPublishSchedule(session([{ role: 'station_manager', showId: 's' }]))).toBe(false);
    expect(canPublishSchedule(session([{ role: 'host', showId: null }]))).toBe(false);
  });

  it('sur mobile, trois entrées et le reste derrière « Plus »', () => {
    const { bar, more } = mobileNav(navItems(session([{ role: 'admin', showId: null }])));
    expect(bar).toHaveLength(3);
    expect(more).toHaveLength(27);
  });
});

describe('bibliothèque', () => {
  it('s’ouvre à l’animateur limité à une émission, pas au commercial', () => {
    expect(paths(session([{ role: 'host', showId: 's' }]))).toContain('/library');
    expect(paths(session([{ role: 'music_programmer', showId: null }]))).toContain('/library');
    expect(paths(session([{ role: 'sales', showId: null }]))).not.toContain('/library');
    expect(paths(session([{ role: 'host', showId: null }], true))).not.toContain('/library');
  });
});

describe('statistiques et relevé', () => {
  it('l’animateur a les statistiques, le programmateur le relevé', () => {
    const host = paths(session([{ role: 'host', showId: 's' }]));
    const programmer = paths(session([{ role: 'music_programmer', showId: null }]));

    expect(host).toContain('/statistics');
    expect(host).toContain('/reports');
    expect(host).not.toContain('/air-log');
    expect(programmer).toContain('/air-log');
    expect(programmer).not.toContain('/statistics');
  });
});

describe('rubriques et recherche', () => {
  const admin = navItems(session([{ role: 'admin', showId: null }]));

  it('chaque entrée du menu est rangée dans une rubrique, une seule fois', () => {
    const grouped = navGroups(admin).flatMap((group) => group.items.map((item) => item.path));

    expect(grouped.toSorted()).toEqual(admin.map((item) => item.path).toSorted());
  });

  it('une rubrique sans entrée permise n’apparaît pas', () => {
    const groups = navGroups(navItems(session([{ role: 'editor', showId: null }])));

    expect(groups.map((group) => group.section)).not.toContain('ads');
  });

  it('la recherche ignore accents, majuscules et ordre des mots', () => {
    expect(searchPages(admin, 'BIBLIOTHEQUE').map((item) => item.path)).toEqual(['/library']);
    expect(searchPages(admin, '')).toHaveLength(admin.length);
    expect(searchPages(admin, 'introuvable')).toEqual([]);
  });

  it('la recherche ne propose que les pages permises', () => {
    const editor = navItems(session([{ role: 'editor', showId: null }]));

    expect(searchPages(editor, 'campagne')).toEqual([]);
  });
});

describe('rail et onglets', () => {
  const sections = (value: Session) => railGroups(navItems(value)).map((group) => group.section);

  it('sans réglages, la rubrique du compte reste dans la barre du haut', () => {
    expect(sections(session([{ role: 'contributor', showId: null }]))).not.toContain('admin');
    expect(sections(session([{ role: 'admin', showId: null }]))).toContain('admin');
  });

  it('les onglets sont les pages de la rubrique ouverte', () => {
    const items = navItems(session([{ role: 'contributor', showId: null }]));
    const sounds = items.find((item) => item.path === '/sounds');
    expect(tabItems(items, sounds).map((item) => item.path)).toContain('/segments');
    expect(tabItems(items, sounds).map((item) => item.path)).not.toContain('/schedule');
  });

  it('l’accueil propose des raccourcis permis seulement', () => {
    const items = navItems(session([{ role: 'contributor', showId: null }]));
    expect(tabItems(items, items[0]).map((item) => item.path)).toEqual([
      '/',
      '/segments',
      '/schedule'
    ]);
  });

  it('hors menu, aucun onglet', () => {
    expect(tabItems(navItems(session([])), undefined)).toEqual([]);
  });
});
