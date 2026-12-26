import { describe, expect, it } from 'vitest';
import { memoryTakes, pendingTakes, sendTake, takeFile, type Take } from './takes';

const take = (id: string, over: Partial<Take> = {}): Take => ({
  id,
  accountId: 'moi',
  showId: 's',
  mimeType: 'audio/webm;codecs=opus',
  startedAt: new Date(2026, 0, 5, 8, 3).getTime(),
  durationMs: 2000,
  ...over
});

async function stored(...takes: Take[]) {
  const store = memoryTakes();
  for (const item of takes) {
    await store.save(item);
    await store.append(item.id, 1, new Blob(['suite']));
    await store.append(item.id, 0, new Blob(['début ']));
  }
  return store;
}

describe('prises gardées dans le navigateur', () => {
  it('ne propose une prise qu’à son auteur, et pas celle d’un autre onglet', async () => {
    const store = await stored(
      take('b', { startedAt: 2 }),
      take('a', { startedAt: 1 }),
      take('c', { accountId: 'autre' }),
      take('d')
    );

    const pending = await pendingTakes(store, 'moi', new Set(['d']));

    expect(pending.map((item) => item.id)).toEqual(['a', 'b']);
  });

  it('refait le même fichier, morceaux dans l’ordre', async () => {
    const store = await stored(take('a'));

    const file = await takeFile(store, take('a'));

    expect(file?.name).toBe('prise-2026-01-05-08h03.webm');
    expect(await file?.text()).toBe('début suite');
    expect((await takeFile(store, take('a', { mimeType: 'audio/mp4' })))?.name).toMatch(/\.mp4$/);
  });

  it('garde la prise tant que l’envoi n’est pas confirmé', async () => {
    const store = await stored(take('a'));

    await expect(
      sendTake(store, take('a'), () => Promise.reject(new Error('coupure')))
    ).rejects.toThrow('coupure');
    expect(await pendingTakes(store, 'moi')).toHaveLength(1);

    await sendTake(store, take('a'), async () => {});
    expect(await pendingTakes(store, 'moi')).toHaveLength(0);
    expect(await store.chunks('a')).toEqual([]);
  });

  it('efface sans l’envoyer une prise sans son', async () => {
    const store = memoryTakes();
    await store.save(take('vide'));
    let sent = false;

    await sendTake(store, take('vide'), async () => (sent = true));

    expect(sent).toBe(false);
    expect(await store.list()).toEqual([]);
  });
});
