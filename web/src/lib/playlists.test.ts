import { describe, expect, it } from 'vitest';
import { canBeFed, percent, settingsOf, type Playlist } from './playlists.ts';

const playlist = { name: 'Gold', weight: 5, enabled: true, attached: true, source: 'songs' };

describe('playlists', () => {
  it("n'alimente qu'une playlist de titres rattachée", () => {
    expect(canBeFed(playlist as Playlist)).toBe(true);
    expect(canBeFed({ ...playlist, attached: false } as Playlist)).toBe(false);
    expect(canBeFed({ ...playlist, source: 'playlists' } as Playlist)).toBe(false);
  });

  it('ne renvoie que les réglages modifiables', () => {
    expect(settingsOf(playlist as Playlist)).toEqual({ name: 'Gold', weight: 5, enabled: true });
  });

  it('écrit un pourcentage, ou rien à calculer', () => {
    expect(percent(0.4)).toBe('40 %');
    expect(percent(0.12345)).toBe('12,3 %');
    expect(percent(null)).toBe('–');
  });
});
