/** Prise faite au micro, gardée dans le navigateur jusqu'à l'envoi confirmé (CHR-07). */
export interface Take {
  id: string;
  /** Une prise n'est montrée qu'à son auteur : le poste peut être partagé. */
  accountId: string;
  showId: string;
  mimeType: string;
  startedAt: number;
  durationMs: number;
}

export interface TakeStore {
  list(): Promise<Take[]>;
  save(take: Take): Promise<void>;
  append(takeId: string, index: number, chunk: Blob): Promise<void>;
  /** Morceaux dans l'ordre de la prise. */
  chunks(takeId: string): Promise<Blob[]>;
  remove(takeId: string): Promise<void>;
}

/** Sans stockage local (navigation privée) : la prise ne survit pas à la fermeture de l'onglet. */
export function memoryTakes(): TakeStore {
  const takes = new Map<string, Take>();
  const parts = new Map<string, Blob[]>();
  return {
    list: async () => [...takes.values()].map((take) => ({ ...take })),
    save: async (take) => void takes.set(take.id, { ...take }),
    append: async (id, index, chunk) => {
      const list = parts.get(id) ?? [];
      list[index] = chunk;
      parts.set(id, list);
    },
    chunks: async (id) => (parts.get(id) ?? []).filter(Boolean),
    remove: async (id) => {
      takes.delete(id);
      parts.delete(id);
    }
  };
}

const done = (transaction: IDBTransaction) =>
  new Promise<void>((resolve, reject) => {
    transaction.oncomplete = () => resolve();
    transaction.onerror = transaction.onabort = () => reject(transaction.error);
  });

const result = <T>(request: IDBRequest<T>) =>
  new Promise<T>((resolve, reject) => {
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error);
  });

/** Copie locale dans IndexedDB. Rejette si le navigateur la refuse. */
export async function indexedTakes(): Promise<TakeStore> {
  const opening = indexedDB.open('azuraportail-takes', 1);
  opening.onupgradeneeded = () => {
    opening.result.createObjectStore('takes', { keyPath: 'id' });
    // Clé [prise, rang] : les morceaux se relisent dans l'ordre.
    opening.result.createObjectStore('chunks');
  };
  const db = await result(opening);
  const range = (id: string) => IDBKeyRange.bound([id, 0], [id, Number.MAX_SAFE_INTEGER]);
  const read = (store: string) => db.transaction(store).objectStore(store);

  return {
    list: () => result<Take[]>(read('takes').getAll()),
    async save(take) {
      const transaction = db.transaction('takes', 'readwrite');
      transaction.objectStore('takes').put({ ...take });
      await done(transaction);
    },
    async append(id, index, chunk) {
      const transaction = db.transaction('chunks', 'readwrite');
      transaction.objectStore('chunks').put(chunk, [id, index]);
      await done(transaction);
    },
    chunks: (id) => result<Blob[]>(read('chunks').getAll(range(id))),
    async remove(id) {
      const transaction = db.transaction(['takes', 'chunks'], 'readwrite');
      transaction.objectStore('takes').delete(id);
      transaction.objectStore('chunks').delete(range(id));
      await done(transaction);
    }
  };
}

/** Prises à proposer : celles du compte, hors celles qu'un autre onglet enregistre ou envoie. */
export async function pendingTakes(
  store: TakeStore,
  accountId: string,
  busy: ReadonlySet<string> = new Set()
): Promise<Take[]> {
  return (await store.list())
    .filter((take) => take.accountId === accountId && !busy.has(take.id))
    .sort((a, b) => a.startedAt - b.startedAt);
}

const extension = (mimeType: string) =>
  mimeType.startsWith('audio/mp4') ? 'mp4' : mimeType.startsWith('audio/ogg') ? 'ogg' : 'webm';

/**
 * Le fichier d'une prise. Toujours le même pour la même prise : un envoi interrompu reprend là où il
 * en était. Nul si aucun son n'a été gardé.
 */
export async function takeFile(store: TakeStore, take: Take): Promise<File | null> {
  const chunks = await store.chunks(take.id);
  if (chunks.every((chunk) => chunk.size === 0)) return null;

  const at = new Date(take.startedAt);
  const two = (value: number) => String(value).padStart(2, '0');
  const name = `prise-${at.getFullYear()}-${two(at.getMonth() + 1)}-${two(at.getDate())}-${two(at.getHours())}h${two(at.getMinutes())}`;
  return new File(chunks, `${name}.${extension(take.mimeType)}`, { type: take.mimeType });
}

/** La copie locale n'est effacée qu'une fois l'envoi confirmé par le serveur. */
export async function sendTake(
  store: TakeStore,
  take: Take,
  upload: (file: File) => Promise<unknown>
): Promise<void> {
  const file = await takeFile(store, take);
  if (file) await upload(file);
  await store.remove(take.id);
}
