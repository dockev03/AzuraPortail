import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError, auditQuery, currentSession, login, logout } from './api';

const respond = (status: number, body?: unknown) =>
  new Response(body === undefined ? null : JSON.stringify(body), { status });

const stub = (...responses: Response[]) => {
  const fetch = vi.fn<typeof globalThis.fetch>();
  for (const response of responses) fetch.mockResolvedValueOnce(response);
  vi.stubGlobal('fetch', fetch);
  return fetch;
};

afterEach(() => vi.unstubAllGlobals());

describe('api', () => {
  it('joint le jeton de la session aux écritures', async () => {
    const fetch = stub(respond(200, { csrfToken: 'jeton' }), respond(204));

    await currentSession();
    await logout();

    expect(fetch.mock.calls[0][1]?.headers).toEqual({});
    expect(fetch.mock.calls[1][1]?.headers).toEqual({ 'X-CSRF-Token': 'jeton' });
  });

  it('renvoie null quand personne n’est connecté', async () => {
    stub(respond(401, { code: 'unauthenticated' }));

    expect(await currentSession()).toBeNull();
  });

  it('traduit le code d’erreur', async () => {
    stub(respond(401, { code: 'invalid_credentials' }));

    await expect(login('a@example.test', 'x')).rejects.toEqual(
      new ApiError(401, 'invalid_credentials')
    );
  });

  it('signale une panne réseau ou une réponse illisible', async () => {
    vi.stubGlobal('fetch', vi.fn().mockRejectedValueOnce(new TypeError('failed')));
    await expect(login('a@example.test', 'x')).rejects.toMatchObject({
      status: 0,
      code: 'network'
    });

    stub(new Response('<html>', { status: 502 }));
    await expect(login('a@example.test', 'x')).rejects.toMatchObject({ status: 502 });
  });
});

describe('auditQuery', () => {
  it('ignore les filtres vides', () => {
    expect(auditQuery({ from: '2026-06-01', to: '', action: undefined }, 'abc')).toBe(
      'from=2026-06-01&cursor=abc'
    );
  });
});
