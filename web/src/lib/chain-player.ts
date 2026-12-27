import { cutMp3 } from '#lib/mp3.ts';
import { amplitude, duckAt, duckRampMs, type Clip, type Listening } from '#lib/voice-mix.ts';

/** Marge pour que les trois sons soient armés avant le premier. */
const armMs = 100;

/**
 * Mixe trois pré-écoutes du portail dans le navigateur. Rien n'est écrit ni envoyé : aucun fichier mixé
 * n'existe. Une seule horloge, celle de la carte son, tient les trois.
 */
export class ChainPlayer {
  private readonly context = new AudioContext();
  private sources: AudioBufferSourceNode[] = [];
  private startedAt = 0;
  private run = 0;

  /** @param files Pré-écoutes entières, déjà reçues. */
  constructor(private readonly files: Record<Clip['key'], Uint8Array<ArrayBuffer>>) {}

  /** À appeler dans le geste de l'utilisateur : sans lui, un navigateur refuse le son. */
  async play(listening: Listening, ended: () => void): Promise<void> {
    this.stop();
    const run = this.run;
    await this.context.resume();
    const parts = await Promise.all(listening.clips.map((clip) => this.decode(clip)));
    if (run !== this.run) return; // Arrêtée ou relancée pendant le décodage.

    this.startedAt = this.context.currentTime + armMs / 1000;
    let last: { source: AudioBufferSourceNode; endMs: number } | undefined;
    for (const [index, clip] of listening.clips.entries()) {
      const part = parts[index];
      const lengthMs = clip.toMs - clip.fromMs;
      if (!part || lengthMs <= 0) continue;
      const source = this.context.createBufferSource();
      const gain = this.context.createGain();
      source.buffer = part.buffer;
      source.connect(gain).connect(this.context.destination);
      this.shape(gain.gain, clip, listening);
      source.start(this.startedAt + clip.atMs / 1000, part.offset, lengthMs / 1000);
      this.sources.push(source);
      if (!last || clip.atMs + lengthMs > last.endMs)
        last = { source, endMs: clip.atMs + lengthMs };
    }
    if (last)
      last.source.onended = () => {
        if (run === this.run) ended();
      };
    else ended();
  }

  get positionMs(): number {
    return Math.max((this.context.currentTime - this.startedAt) * 1000, 0);
  }

  stop() {
    this.run++;
    for (const source of this.sources) source.stop();
    this.sources = [];
  }

  close() {
    this.stop();
    void this.context.close();
  }

  private async decode(clip: Clip) {
    if (clip.toMs <= clip.fromMs) return null;
    const part = cutMp3(this.files[clip.key], clip.fromMs, clip.toMs);
    if (!part) throw new Error('unreadable');
    return {
      buffer: await this.context.decodeAudioData(part.bytes.buffer),
      offset: part.offset
    };
  }

  /** Volume du titre, baissé sous la voix. */
  private shape(gain: AudioParam, clip: Clip, listening: Listening) {
    const at = (ms: number) =>
      amplitude(clip.gainDb + (clip.key === 'voice' ? 0 : duckAt(listening, ms)));
    const { voiceStartMs, voiceEndMs } = listening;
    gain.setValueAtTime(at(clip.atMs), this.startedAt + clip.atMs / 1000);
    if (clip.key === 'voice') return;
    for (const ms of [voiceStartMs - duckRampMs, voiceStartMs, voiceEndMs, voiceEndMs + duckRampMs])
      // Exponentielle : une ligne droite en décibels, comme `duckAt`.
      if (ms > clip.atMs) gain.exponentialRampToValueAtTime(at(ms), this.startedAt + ms / 1000);
  }
}

/** Attend que le worker ait préparé la pré-écoute d'un titre. */
export async function previewBytes(
  url: string,
  signal: AbortSignal
): Promise<Uint8Array<ArrayBuffer>> {
  for (let attempt = 0; attempt < 150; attempt++) {
    const response = await fetch(url, { signal });
    if (!response.ok) break;
    if (response.status !== 202) return new Uint8Array(await response.arrayBuffer());
    await new Promise((resolve) => setTimeout(resolve, 2000));
    signal.throwIfAborted();
  }
  throw new Error('unavailable');
}
