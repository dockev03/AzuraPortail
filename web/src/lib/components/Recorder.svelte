<script lang="ts">
  import Mic from '@lucide/svelte/icons/mic';
  import Pause from '@lucide/svelte/icons/pause';
  import Square from '@lucide/svelte/icons/square';
  import { onMount } from 'svelte';
  import { SvelteMap, SvelteSet } from 'svelte/reactivity';
  import { ApiError } from '#lib/api.ts';
  import { duration } from '#lib/audio.ts';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import { maxTakeMs, Microphone, TakeRecorder, takeType } from '#lib/recorder.ts';
  import {
    indexedTakes,
    memoryTakes,
    pendingTakes,
    sendTake,
    takeFile,
    type Take,
    type TakeStore
  } from '#lib/takes.ts';
  import { uploadSound } from '#lib/upload.ts';

  interface Props {
    accountId: string;
    /** Chronique choisie pour la prochaine prise. */
    showId: string;
    shows: { id: string; name: string }[];
    onsent: () => Promise<void>;
  }

  let { accountId, showId, shows, onsent }: Props = $props();

  let store: TakeStore | undefined;
  let microphone: Microphone | undefined;
  let recording: TakeRecorder | undefined;
  /** Libère le verrou de la prise en cours : les autres onglets ne la proposent pas. */
  let unlock: (() => Promise<unknown>) | undefined;

  let phase = $state<'closed' | 'ready' | 'recording' | 'paused' | 'busy'>('closed');
  let devices = $state<MediaDeviceInfo[]>([]);
  let deviceId = $state('');
  let meter = $state(0);
  let elapsed = $state(0);
  let error = $state('');
  let interrupted = $state(false);
  let volatile = $state(false);
  let takes = $state<Take[]>([]);
  const previews = new SvelteMap<string, string>();
  const sending = new SvelteMap<string, number>();
  const failures = new SvelteMap<string, string>();
  const busy = new SvelteSet<string>();

  const supported =
    typeof MediaRecorder !== 'undefined' && !!globalThis.navigator?.mediaDevices?.getUserMedia;
  const showName = (id: string) => shows.find((show) => show.id === id)?.name ?? '';

  /** Rend la fonction qui relâche le verrou, et attend qu'il soit vraiment libre. */
  function lock(id: string): () => Promise<unknown> {
    let release = () => {};
    const until = new Promise<void>((resolve) => (release = resolve));
    const held = navigator.locks?.request(`take:${id}`, () => until);
    return async () => {
      release();
      await held;
    };
  }

  async function refresh() {
    if (!store) return;
    const held = (await navigator.locks?.query())?.held ?? [];
    const others = new SvelteSet(held.map((item) => item.name?.replace(/^take:/, '') ?? ''));
    if (recording) others.add(recording.take.id);
    takes = await pendingTakes(store, accountId, others);
    for (const take of takes) {
      if (previews.has(take.id)) continue;
      const file = await takeFile(store, take);
      if (file) previews.set(take.id, URL.createObjectURL(file));
    }
  }

  function forget(id: string) {
    const url = previews.get(id);
    if (url) URL.revokeObjectURL(url);
    previews.delete(id);
    failures.delete(id);
  }

  const listDevices = async () => {
    devices = (await navigator.mediaDevices.enumerateDevices()).filter(
      (device) => device.kind === 'audioinput' && device.deviceId
    );
  };

  async function openMicrophone(id?: string) {
    error = '';
    try {
      microphone ??= new Microphone(() => {
        if (phase !== 'recording') return;
        pause();
        interrupted = true;
      });
      await microphone.open(id);
      deviceId = microphone.deviceId;
      await listDevices();
      if (phase === 'closed') phase = 'ready';
      return true;
    } catch {
      error = t('record.denied');
      return false;
    }
  }

  async function start() {
    const type = takeType((candidate) => MediaRecorder.isTypeSupported(candidate));
    if (!store || !microphone || !type) return;
    if (!microphone.live && !(await openMicrophone(deviceId))) return;

    const take = {
      id: crypto.randomUUID(),
      accountId,
      showId,
      mimeType: type,
      startedAt: Date.now(),
      durationMs: 0
    };
    unlock = lock(take.id);
    try {
      recording = await TakeRecorder.start(store, take, microphone.recording, () => {
        error = t('record.storage_failed');
        void stop();
      });
      interrupted = false;
      elapsed = 0;
      phase = 'recording';
    } catch {
      await unlock();
      error = t('record.failed');
    }
  }

  function pause() {
    recording?.pause();
    phase = 'paused';
  }

  async function resume() {
    // Après un appel ou un micro débranché, il faut le rouvrir.
    if (!microphone?.live && !(await openMicrophone())) return;
    interrupted = false;
    recording?.resume();
    phase = 'recording';
  }

  async function stop() {
    if (!recording) return;
    phase = 'busy';
    const current = recording;
    await current.stop();
    recording = undefined;
    await unlock?.();
    interrupted = false;
    await refresh();
    phase = 'ready';
  }

  async function send(take: Take) {
    if (!store) return;
    // La chronique d'origine, sauf si le dépôt n'y est plus permis.
    const target = shows.some((show) => show.id === take.showId) ? take.showId : showId;
    failures.delete(take.id);
    sending.set(take.id, 0);
    busy.add(take.id);
    try {
      const upload = (file: File) =>
        uploadSound({ showId: target, recording: true }, file, {
          progress: (ratio) => sending.set(take.id, Math.floor(ratio * 100))
        });
      if (navigator.locks) {
        await navigator.locks.request(`take:${take.id}`, () => sendTake(store!, take, upload));
      } else {
        await sendTake(store, take, upload);
      }
      forget(take.id);
      await refresh();
      await onsent();
    } catch (cause) {
      failures.set(take.id, cause instanceof ApiError ? cause.message : errorMessage(undefined));
    } finally {
      sending.delete(take.id);
      busy.delete(take.id);
    }
  }

  async function discard(take: Take) {
    await store?.remove(take.id);
    forget(take.id);
    await refresh();
  }

  onMount(() => {
    void (async () => {
      try {
        store = await indexedTakes();
      } catch {
        store = memoryTakes();
        volatile = true;
      }
      await refresh();
    })();

    let frame: number;
    const draw = () => {
      meter = microphone?.level() ?? 0;
      if (recording) {
        elapsed = recording.elapsed();
        if (phase === 'recording' && elapsed >= maxTakeMs) void stop();
      }
      frame = requestAnimationFrame(draw);
    };
    draw();

    return () => {
      cancelAnimationFrame(frame);
      // Page quittée en cours de prise : elle est terminée et reste à envoyer.
      void recording
        ?.stop()
        .catch(() => {})
        .finally(() => unlock?.());
      microphone?.close();
      for (const url of previews.values()) URL.revokeObjectURL(url);
    };
  });

  // L'écran du téléphone ne doit pas s'éteindre pendant la prise.
  $effect(() => {
    if (phase !== 'recording' || !navigator.wakeLock) return;
    const wake = navigator.wakeLock.request('screen').catch(() => undefined);
    return () => void wake.then((sentinel) => sentinel?.release());
  });
</script>

{#if !supported}
  <Notice kind="warning">{t('record.unsupported')}</Notice>
{:else}
  <section class="card" aria-labelledby="record-heading">
    <h2 id="record-heading">{t('record.heading')}</h2>

    {#if error}
      <Notice kind="error">{error}</Notice>
    {/if}
    {#if volatile}
      <Notice kind="warning">{t('record.no_storage')}</Notice>
    {/if}
    {#if interrupted}
      <Notice kind="warning">{t('record.interrupted')}</Notice>
    {/if}

    {#if phase === 'closed'}
      <button type="button" onclick={() => openMicrophone()}>
        <Mic size={18} strokeWidth={1.5} aria-hidden="true" />
        {t('record.open')}
      </button>
    {:else}
      <label>
        {t('record.device')}
        <select
          value={deviceId}
          disabled={phase !== 'ready'}
          onchange={(event) => openMicrophone(event.currentTarget.value)}
        >
          {#each devices as device, index (device.deviceId)}
            <option value={device.deviceId}>
              {device.label || `${t('record.device')} ${index + 1}`}
            </option>
          {/each}
        </select>
      </label>
      <meter min="0" max="1" high="0.95" value={meter} aria-label={t('record.level')}></meter>
      <div class="row">
        <span class="time" role="timer">{duration(elapsed)}</span>
        {#if phase === 'recording'}
          <span class="badge wait" role="status">{t('record.recording')}</span>
          <button type="button" onclick={pause}>
            <Pause size={18} strokeWidth={1.5} aria-hidden="true" />
            {t('record.pause')}
          </button>
        {:else if phase === 'paused'}
          <span class="badge" role="status">{t('record.paused')}</span>
          <button type="button" onclick={resume}>
            <Mic size={18} strokeWidth={1.5} aria-hidden="true" />
            {t('record.resume')}
          </button>
        {:else}
          <button type="button" disabled={phase !== 'ready' || !showId} onclick={start}>
            <Mic size={18} strokeWidth={1.5} aria-hidden="true" />
            {t('record.start')}
          </button>
        {/if}
        {#if phase === 'recording' || phase === 'paused'}
          <button type="button" class="ghost" onclick={stop}>
            <Square size={18} strokeWidth={1.5} aria-hidden="true" />
            {t('record.stop')}
          </button>
        {/if}
      </div>
    {/if}
  </section>
{/if}

{#if takes.length > 0}
  <h2>{t('record.pending')}</h2>
  <ul class="list-plain">
    {#each takes as take (take.id)}
      <li class="card">
        <div class="row">
          <strong>{t('record.take')}</strong>
          <span class="badge">{showName(take.showId)}</span>
          <span class="muted">
            {new Date(take.startedAt).toLocaleString('fr-FR', {
              dateStyle: 'short',
              timeStyle: 'short'
            })} · {duration(take.durationMs)}
          </span>
        </div>
        {#if previews.has(take.id)}
          <audio controls preload="metadata" src={previews.get(take.id)}></audio>
        {/if}
        {#if failures.has(take.id)}
          <Notice kind="error">{t('record.send_failed')} {failures.get(take.id)}</Notice>
        {/if}
        {#if sending.has(take.id)}
          <progress max="100" value={sending.get(take.id)} aria-label={t('record.sending')}
          ></progress>
        {:else}
          <div class="row">
            <button
              type="button"
              disabled={busy.has(take.id) || !showId}
              onclick={() => send(take)}
            >
              {t('record.send')}
            </button>
            <ConfirmButton
              label={t('record.discard')}
              warning={t('record.discard_confirm')}
              onconfirm={() => discard(take)}
            />
          </div>
        {/if}
      </li>
    {/each}
  </ul>
{/if}

<style>
  meter,
  progress,
  audio {
    display: block;
    width: 100%;
    margin-block: var(--space);
  }

  progress {
    accent-color: var(--color-primary-strong);
  }

  .time {
    font-variant-numeric: tabular-nums;
    font-size: 1.5rem;
  }
</style>
