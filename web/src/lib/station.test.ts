import { afterEach, describe, expect, it, vi } from 'vitest';
import { branding, saveTheme, uploadImage } from './station';

const stub = (response: Response) => {
  const fetch = vi.fn<typeof globalThis.fetch>().mockResolvedValueOnce(response);
  vi.stubGlobal('fetch', fetch);
  return fetch;
};

afterEach(() => vi.unstubAllGlobals());

describe('station', () => {
  it('envoie une image telle quelle et le thème en JSON', async () => {
    let fetch = stub(new Response(null, { status: 204 }));
    const file = new Blob(['x'], { type: 'image/webp' });
    await uploadImage('logo-dark', file);
    expect(fetch.mock.calls[0][1]?.body).toBe(file);
    expect(fetch.mock.calls[0][1]?.headers).toEqual({ 'Content-Type': 'image/webp' });

    fetch = stub(new Response(null, { status: 204 }));
    await saveTheme({
      primary: 'a',
      secondary: 'b',
      appearance: 'auto',
      radius: 'large',
      density: 'compact'
    });
    expect(fetch.mock.calls[0][1]?.headers).toEqual({ 'Content-Type': 'application/json' });
  });

  it('garde un nom par défaut quand le portail ne répond pas', async () => {
    vi.stubGlobal('fetch', vi.fn().mockRejectedValueOnce(new TypeError('failed')));

    expect((await branding()).name).toBe('AzuraPortail');
  });
});
