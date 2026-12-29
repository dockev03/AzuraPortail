import { ApiError, request } from '#lib/api.ts';

interface Upload {
  id: string;
  size: number;
  received: number;
  chunkSize: number;
}

/** Taille annoncée par le serveur, connue ici pour l'empreinte qui reconnaît le fichier. */
export const chunkSize = 5 * 1024 * 1024;

const hex = async (blob: Blob) =>
  [...new Uint8Array(await crypto.subtle.digest('SHA-256', await blob.arrayBuffer()))]
    .map((byte) => byte.toString(16).padStart(2, '0'))
    .join('');

const retryable = (error: unknown) =>
  error instanceof ApiError &&
  (error.status === 0 ||
    error.status >= 500 ||
    error.code === 'upload_offset' ||
    error.code === 'upload_corrupted');

export interface UploadOptions {
  progress: (ratio: number) => void;
  signal?: AbortSignal;
  /** Attente entre deux essais, remplacée dans les tests. */
  wait?: (ms: number) => Promise<void>;
}

/**
 * Envoie un fichier par morceaux (CHR-01). Le serveur sait où il en est : après une coupure, le même
 * fichier repart de là. Renvoie l'identifiant du son.
 */
export async function uploadSound(
  target:
    | { showId: string; recording?: boolean }
    | { campaignId: string }
    | { jingle: true }
    | { montageTaskId: string }
    | { recordingPartId: string },
  file: File,
  { progress, signal, wait = (ms) => new Promise((done) => setTimeout(done, ms)) }: UploadOptions
): Promise<string> {
  const fingerprint = await hex(file.slice(0, chunkSize));
  let upload = await request<Upload>('POST', '/api/uploads', {
    ...target,
    fileName: file.name,
    size: file.size,
    fingerprint
  });

  let failures = 0;
  while (upload.received < file.size) {
    signal?.throwIfAborted();
    progress(upload.received / file.size);
    const chunk = file.slice(upload.received, upload.received + upload.chunkSize);
    try {
      upload = await request<Upload>(
        'PUT',
        `/api/uploads/${upload.id}?offset=${upload.received}`,
        chunk,
        { 'X-Chunk-SHA256': await hex(chunk) }
      );
      failures = 0;
    } catch (error) {
      if (!retryable(error) || ++failures > 5) throw error;
      await wait(1000 * 2 ** (failures - 1));
      // Le morceau est peut-être arrivé sans que la réponse revienne.
      upload = await request<Upload>('GET', `/api/uploads/${upload.id}`).catch(() => upload);
    }
  }

  progress(1);
  return (await request<{ id: string }>('POST', `/api/uploads/${upload.id}/complete`)).id;
}
