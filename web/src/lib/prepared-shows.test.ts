import { describe, expect, it } from 'vitest';
import {
  canMove,
  canPlaceVoice,
  isTrouble,
  rowsOf,
  songLabel,
  type PreparedEvent,
  type PreparedItem
} from './prepared-shows.ts';

const item = (id: string, at: string, kind: 'track' | 'voice' = 'track', trackId = id) =>
  ({ id, at, kind, trackId: kind === 'track' ? trackId : null }) as PreparedItem;
const event = (at: string) => ({ kind: 'ad', at, label: 'Écran' }) as PreparedEvent;

describe('émission préparée', () => {
  const items = [
    item('a', '10:00'),
    item('v', '10:03', 'voice'),
    item('b', '10:04'),
    item('c', '10:08')
  ];

  it('place écrans et chroniques à leur heure, jamais entre une voix et son titre', () => {
    const rows = rowsOf({ items, events: [event('10:02'), event('10:30')] });
    expect(rows.map((row) => row.item?.id ?? row.event?.at)).toEqual([
      'a',
      'v',
      '10:02',
      'b',
      'c',
      '10:30'
    ]);
  });

  it('propose une voix seulement entre deux titres', () => {
    expect(items.map((_, index) => canPlaceVoice(items, index))).toEqual([
      false,
      false,
      true,
      false
    ]);
    expect(canPlaceVoice([item('a', '10:00'), { ...item('g', '10:04'), trackId: null }], 0)).toBe(
      false
    );
  });

  it('déplace un titre parmi les titres, sans compter les voix', () => {
    expect(canMove(items, 'a', -1)).toBe(false);
    expect(canMove(items, 'a', 1)).toBe(true);
    expect(canMove(items, 'c', 1)).toBe(false);
    expect(canMove(items, 'v', 1)).toBe(false);
  });

  it('ne signale que les états qui demandent une action ou une vérification', () => {
    expect((['waiting', 'ready', 'on_air', 'ended', 'aired'] as const).some(isTrouble)).toBe(false);
    expect((['stopped', 'hold_slot', 'partial', 'missed'] as const).every(isTrouble)).toBe(true);
    expect(isTrouble(null)).toBe(false);
  });

  it('nomme un titre avec son artiste quand il en a un', () => {
    expect(songLabel({ artist: 'Groupe', title: 'Titre' })).toBe('Groupe - Titre');
    expect(songLabel({ artist: '', title: 'Titre' })).toBe('Titre');
  });
});
