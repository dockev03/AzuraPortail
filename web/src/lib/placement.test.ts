import { describe, expect, it } from 'vitest';
import type { AdPlacement, PlannedBreak } from './api.ts';
import fr from './i18n/fr.json';
import { isAired, reasonsOf } from './placement.ts';

describe('placement', () => {
  const placement: AdPlacement = {
    aired: 0,
    missed: 0,
    madeGood: 0,
    rescheduled: 0,
    awaiting: 0,
    upcoming: 3,
    missing: 4,
    reasons: { full: 2, competitor: 5, used: 2, window: 0 },
    until: '2027-03-28',
    isPending: false
  };

  it('classe les motifs du plus fréquent au moins fréquent', () => {
    expect(reasonsOf(placement)).toEqual([
      ['competitor', 5],
      ['full', 2],
      ['used', 2]
    ]);
  });

  it('chaque motif du serveur a son texte', () => {
    const codes = [
      'jingle',
      'overlap',
      'frozen',
      'window',
      'sector',
      'no_spot',
      'too_long',
      'used',
      'advertiser',
      'competitor',
      'full',
      'excluded'
    ];
    for (const code of codes) expect(fr).toHaveProperty([`placement.reason_${code}`]);
  });

  it('chaque refus d’un spot à la main a son texte', () => {
    const codes = [
      'jingle',
      'overlap',
      'window',
      'sector',
      'no_spot',
      'too_long',
      'advertiser',
      'competitor',
      'full',
      'campaign',
      'quota'
    ];
    for (const code of codes) expect(fr).toHaveProperty([`errors.placement_${code}`]);
  });

  it('un écran vidé de ses spots n’est pas diffusé', () => {
    const spot = {
      campaignId: 'c',
      campaign: '',
      advertiser: '',
      spot: '',
      durationMs: 1,
      isMakeGood: false,
      isManual: false
    };
    for (const status of ['cancelled', 'excluded'] as const) {
      expect(isAired({ spots: [{ ...spot, status }] } as PlannedBreak)).toBe(false);
    }
    expect(isAired({ spots: [{ ...spot, status: 'planned' }] } as PlannedBreak)).toBe(true);
  });
});
