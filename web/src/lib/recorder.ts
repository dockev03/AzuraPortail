import type { Take, TakeStore } from '#lib/takes.ts';

/** Sous la limite de 3 heures du serveur. */
export const maxTakeMs = (2 * 60 + 55) * 60 * 1000;

/** Le premier format que le navigateur sait écrire. WebM d'abord ; MP4 pour les Safari anciens. */
export const takeType = (supported: (type: string) => boolean): string | undefined =>
  ['audio/webm;codecs=opus', 'audio/ogg;codecs=opus', 'audio/mp4'].find(supported);

/** Niveau du vumètre, de 0 à 1 sur 60 dB. */
export function level(samples: Float32Array): number {
  let peak = 0;
  for (const sample of samples) peak = Math.max(peak, Math.abs(sample));
  return peak === 0 ? 0 : Math.min(1, Math.max(0, 1 + (20 * Math.log10(peak)) / 60));
}

/**
 * Micro choisi, mené dans un graphe audio : l'enregistreur garde la même entrée quand le micro est
 * perdu (appel, casque débranché) puis rouvert, et la prise continue à la suite.
 */
export class Microphone {
  private context = new AudioContext();
  private output = this.context.createMediaStreamDestination();
  private analyser = this.context.createAnalyser();
  private samples = new Float32Array(this.analyser.fftSize);
  private source?: MediaStreamAudioSourceNode;
  private stream?: MediaStream;

  constructor(private readonly interrupted: () => void) {
    this.output.channelCount = 1;
    this.context.onstatechange = () => {
      if (this.context.state !== 'running' && this.context.state !== 'closed') this.interrupted();
    };
  }

  get recording(): MediaStream {
    return this.output.stream;
  }

  get deviceId(): string {
    return this.stream?.getAudioTracks()[0]?.getSettings().deviceId ?? '';
  }

  get live(): boolean {
    const track = this.stream?.getAudioTracks()[0];
    return track?.readyState === 'live' && !track.muted && this.context.state === 'running';
  }

  async open(deviceId?: string): Promise<void> {
    const stream = await navigator.mediaDevices.getUserMedia({
      // Pas de traitement d'appel téléphonique : le portail règle le volume ensuite (CHR-06).
      audio: {
        deviceId: deviceId ? { exact: deviceId } : undefined,
        echoCancellation: false,
        noiseSuppression: false,
        autoGainControl: true
      }
    });
    this.release();
    this.stream = stream;
    const track = stream.getAudioTracks()[0];
    track.onmute = track.onended = () => this.interrupted();
    this.source = this.context.createMediaStreamSource(stream);
    this.source.connect(this.analyser);
    this.source.connect(this.output);
    await this.context.resume();
  }

  level(): number {
    this.analyser.getFloatTimeDomainData(this.samples);
    return level(this.samples);
  }

  private release() {
    this.source?.disconnect();
    for (const track of this.stream?.getTracks() ?? []) {
      track.onmute = track.onended = null;
      track.stop();
    }
  }

  close() {
    this.release();
    void this.context.close();
  }
}

/** Une prise en cours : chaque seconde de son est écrite dans la copie locale. */
export class TakeRecorder {
  private recorder: MediaRecorder;
  private writes: Promise<void> = Promise.resolve();
  private index = 0;
  private recorded = 0;
  private since: number | null = null;
  private stopped: Promise<void>;

  private constructor(
    private readonly store: TakeStore,
    readonly take: Take,
    stream: MediaStream,
    failed: () => void
  ) {
    this.recorder = new MediaRecorder(stream, {
      mimeType: take.mimeType,
      audioBitsPerSecond: 128_000
    });
    this.recorder.ondataavailable = ({ data }) => {
      if (data.size === 0) return;
      const index = this.index++;
      this.take.durationMs = this.elapsed();
      this.writes = this.writes
        .then(async () => {
          await this.store.append(take.id, index, data);
          await this.store.save(this.take);
        })
        .catch(failed);
    };
    this.recorder.onerror = failed;
    this.stopped = new Promise((resolve) => (this.recorder.onstop = () => resolve()));
  }

  static async start(
    store: TakeStore,
    take: Take,
    stream: MediaStream,
    failed: () => void
  ): Promise<TakeRecorder> {
    await store.save(take);
    const recording = new TakeRecorder(store, take, stream, failed);
    recording.recorder.start(1000);
    recording.since = performance.now();
    return recording;
  }

  /** Durée de son enregistrée, pauses exclues. */
  elapsed(): number {
    return this.recorded + (this.since === null ? 0 : performance.now() - this.since);
  }

  pause() {
    if (this.recorder.state !== 'recording') return;
    this.recorded = this.elapsed();
    this.since = null;
    this.recorder.requestData();
    this.recorder.pause();
  }

  resume() {
    if (this.recorder.state !== 'paused') return;
    this.recorder.resume();
    this.since = performance.now();
  }

  /** Termine le fichier et attend que tout soit écrit. */
  async stop(): Promise<void> {
    const duration = this.elapsed();
    this.recorded = duration;
    this.since = null;
    if (this.recorder.state !== 'inactive') this.recorder.stop();
    await this.stopped;
    this.take.durationMs = duration;
    await this.writes;
    await this.store.save(this.take).catch(() => {});
  }
}
