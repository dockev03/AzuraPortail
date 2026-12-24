import { afterEach, describe, expect, it, vi } from 'vitest';
import { uploadSound } from './upload';

const respond = (status: number, body?: unknown) =>
  new Response(body === undefined ? null : JSON.stringify(body), { status });

const state = (received: number) => respond(200, { id: 'e', size: 10, received, chunkSize: 4 });

afterEach(() => vi.unstubAllGlobals());

describe('envoi par morceaux', () => {
  it('reprend où le serveur en est, même après une coupure', async () => {
    const fetch = vi.fn<typeof globalThis.fetch>();
    fetch
      .mockResolvedValueOnce(state(4)) // Déjà 40 % sur le serveur.
      .mockRejectedValueOnce(new TypeError('coupure'))
      .mockResolvedValueOnce(state(8)) // Le morceau était pourtant arrivé.
      .mockResolvedValueOnce(state(10))
      .mockResolvedValueOnce(respond(201, { id: 'son' }));
    vi.stubGlobal('fetch', fetch);
    const progress: number[] = [];

    const id = await uploadSound({ showId: 's' }, new File(['0123456789'], 'a.mp3'), {
      progress: (ratio) => progress.push(ratio),
      wait: async () => {}
    });

    expect(id).toBe('son');
    expect(progress).toEqual([0.4, 0.8, 1]);
    expect(fetch.mock.calls.map(([path]) => path)).toEqual([
      '/api/uploads',
      '/api/uploads/e?offset=4',
      '/api/uploads/e',
      '/api/uploads/e?offset=8',
      '/api/uploads/e/complete'
    ]);
  });

  it('n’insiste pas sur un refus', async () => {
    const fetch = vi.fn<typeof globalThis.fetch>();
    fetch.mockResolvedValueOnce(respond(409, { code: 'show_inactive' }));
    vi.stubGlobal('fetch', fetch);

    await expect(
      uploadSound({ showId: 's' }, new File(['x'], 'a.mp3'), { progress: () => {} })
    ).rejects.toMatchObject({ code: 'show_inactive' });
    expect(fetch).toHaveBeenCalledTimes(1);
  });
});
