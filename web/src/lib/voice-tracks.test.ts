import { describe, expect, it } from 'vitest';
import {
  blocker,
  placementOf,
  songOf,
  stateOf,
  warningsOf,
  type VoiceTrackForm
} from './voice-tracks.ts';

const a = { id: 'a', label: 'A' };
const b = { id: 'b', label: 'B' };
const form = (change: Partial<VoiceTrackForm> = {}): VoiceTrackForm => ({
  soundId: 'voix',
  date: '2027-01-11',
  time: '07:30',
  validTo: '2027-02-11',
  repeat: false,
  days: [],
  chain: false,
  previous: null,
  next: null,
  ...change
});

describe('interventions', () => {
  it('une voix seule n’envoie aucun titre, même choisi avant', () => {
    expect(placementOf(form({ previous: a, next: b }))).toEqual({
      soundId: 'voix',
      date: '2027-01-11',
      time: '07:30:00',
      validTo: '2027-01-11',
      days: [],
      previousTrackId: null,
      nextTrackId: null,
      mix: null
    });
  });

  it('un enchaînement envoie ses deux titres et une seule date', () => {
    const placement = placementOf(
      form({ chain: true, previous: a, next: b, repeat: true, days: ['monday'] })
    );
    expect(placement).toMatchObject({ previousTrackId: 'a', nextTrackId: 'b' });
    expect(placement).toMatchObject({ validTo: '2027-01-11', days: [] });
  });

  it('le calage ne part qu’avec un enchaînement', () => {
    const mix = { voiceLeadMs: 6000, nextLeadMs: 2000, musicDuckDb: -12 };
    expect(placementOf(form({ chain: true, previous: a, next: b, mix })).mix).toEqual(mix);
    expect(placementOf(form({ previous: a, next: b, mix })).mix).toBeNull();
  });

  it('dit ce qui manque', () => {
    expect(blocker(form({ soundId: '' }))).toBe('voice_track.need_sound');
    expect(blocker(form({ repeat: true }))).toBe('voice_track.need_day');
    expect(blocker(form({ chain: true, previous: a }))).toBe('voice_track.need_songs');
    expect(blocker(form({ chain: true, previous: a, next: a }))).toBe('voice_track.same_song');
    const chain = form({ chain: true, previous: a, next: b, repeat: true });
    expect(blocker(chain)).toBe('voice_mix.loading');
    expect(blocker({ ...chain, mix: null })).toBeNull();
    expect(blocker(form())).toBeNull();
  });

  it('un direct et un écran publicitaire se confirment', () => {
    expect(warningsOf({ scheduledLive: false, delaysAds: false })).toEqual([]);
    expect(warningsOf({ scheduledLive: true, delaysAds: true })).toEqual([
      'voice_track.live_warning',
      'voice_track.ads_warning'
    ]);
  });

  it('un titre retiré d’AzuraCast est signalé, une programmation annulée ne l’est plus', () => {
    const item = { cancelledAt: null, lastOutcome: null, issue: 'unknown_media' };
    expect(stateOf(item)).toBe('voice_track.issue_unknown_media');
    expect(stateOf({ ...item, cancelledAt: '2027-01-10T00:00:00Z' })).toBe('voice_track.cancelled');
    expect(stateOf({ ...item, issue: 'voice_track_unavailable' })).toBe('voice_track.issue_plugin');
    expect(stateOf({ ...item, issue: null, lastOutcome: 'partial' })).toBe(
      'segments.state_partial'
    );
    expect(stateOf({ ...item, issue: null })).toBeNull();
  });

  it('nomme un titre, même sans artiste ni tag', () => {
    expect(songOf({ id: 'a', artist: 'Artiste', title: 'Titre', path: 'x.mp3' }).label).toBe(
      'Artiste - Titre'
    );
    expect(songOf({ id: 'a', artist: '', title: '', path: 'x.mp3' }).label).toBe('x.mp3');
  });
});
