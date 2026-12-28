import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  confirmStep,
  needsReminder,
  neighbour,
  resumeAt,
  setupSteps,
  workerRunning,
  type SetupState
} from './setup.ts';

afterEach(() => vi.unstubAllGlobals());

const state = (completed: boolean, dismissed: boolean) => ({ completed, dismissed }) as SetupState;

describe('assistant de configuration', () => {
  it('reprend à la première étape qui reste', () => {
    expect(resumeAt([])).toBe('admin');
    expect(resumeAt(['admin', 'theme'])).toBe('station');
    expect(resumeAt([...setupSteps])).toBe('admin');
  });

  it('ne sort pas de la liste des étapes', () => {
    expect(neighbour('admin', -1)).toBeUndefined();
    expect(neighbour('admin', 1)).toBe('station');
    expect(neighbour('mail', 1)).toBeUndefined();
  });

  it('rappelle tant que rien n’est terminé ni masqué', () => {
    expect(needsReminder(state(false, false))).toBe(true);
    expect(needsReminder(state(true, false))).toBe(false);
    expect(needsReminder(state(false, true))).toBe(false);
  });

  it('valide une étape par sa propre adresse, sans corps', async () => {
    const fetch = vi.fn().mockResolvedValue(new Response(null, { status: 204 }));
    vi.stubGlobal('fetch', fetch);

    await confirmStep('theme');

    expect(fetch).toHaveBeenCalledWith(
      '/api/settings/setup/steps/theme',
      expect.objectContaining({ method: 'PUT', body: undefined })
    );
  });

  it('signale des tâches de fond arrêtées ou injoignables', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(null, { status: 503 })));
    expect(await workerRunning()).toBe(false);
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError()));
    expect(await workerRunning()).toBe(false);
  });
});
