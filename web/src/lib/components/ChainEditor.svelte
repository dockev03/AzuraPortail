<script lang="ts">
  import Play from '@lucide/svelte/icons/play';
  import Square from '@lucide/svelte/icons/square';
  import { onMount, untrack } from 'svelte';
  import type { SoundVersion, VoiceMix } from '#lib/api.ts';
  import { ChainPlayer, previewBytes } from '#lib/chain-player.ts';
  import Notice from '#lib/components/Notice.svelte';
  import TimeField from '#lib/components/TimeField.svelte';
  import { cueBase, cueSheet } from '#lib/cues.ts';
  import { preciseTime } from '#lib/edits.ts';
  import { t } from '#lib/i18n/index.ts';
  import {
    coversSinging,
    defaultDuckDb,
    listeningOf,
    maxHeardMs,
    minDuckDb,
    mixOf,
    songPart,
    voicePart,
    type Chain
  } from '#lib/voice-mix.ts';
  import type { Song } from '#lib/voice-tracks.ts';

  interface Props {
    soundId: string;
    version: Pick<SoundVersion, 'id' | 'durationMs'>;
    previous: Song;
    next: Song;
    /** Absent : repères en cours de lecture. Nul : illisibles, les trois sons iront à la suite. */
    mix: VoiceMix | null | undefined;
    /** Calage déjà enregistré, repris à l’ouverture. */
    saved?: VoiceMix | null;
  }

  /** Remonté à chaque changement de son ou de titre. */
  let { soundId, version, previous, next, mix = $bindable(), saved = null }: Props = $props();

  let chain = $state.raw<Chain>();
  let unreadable = $state(false);
  let sound = $state<'preparing' | 'ready' | 'failed'>('preparing');
  let player: ChainPlayer | undefined;
  /** Avance choisie. Nulle : celle des repères. */
  let lead = $state<number | null>(untrack(() => saved?.voiceLeadMs ?? null));
  let duck = $state(untrack(() => saved?.musicDuckDb ?? defaultDuckDb));
  let playing = $state<'sequence' | 'overlap' | null>(null);
  let position = $state(0);

  const current = $derived(chain ? mixOf(chain, lead, duck) : undefined);
  const heard = $derived(
    chain && current
      ? { sequence: listeningOf(chain, null), overlap: listeningOf(chain, current) }
      : undefined
  );
  const tooLong = $derived(!!heard && heard.sequence.lengthMs > maxHeardMs);

  $effect(() => {
    mix = unreadable ? null : current;
    // Ce qu'on entendait n'est plus ce qui est réglé.
    untrack(stop);
  });

  function stop() {
    player?.stop();
    playing = null;
  }

  async function listen(kind: 'sequence' | 'overlap') {
    if (playing === kind) return stop();
    if (!player || !heard) return;
    playing = kind;
    position = 0;
    try {
      await player.play(heard[kind], () => (playing = null));
    } catch {
      playing = null;
      sound = 'failed';
    }
  }

  onMount(() => {
    const abort = new AbortController();
    void (async () => {
      try {
        const [before, after] = await Promise.all([cueSheet(previous.id), cueSheet(next.id)]);
        if (abort.signal.aborted) return;
        chain = {
          previous: songPart(before),
          voice: voicePart(version, before.autoCue === true),
          next: songPart(after)
        };
      } catch {
        if (!abort.signal.aborted) unreadable = true;
        return;
      }
      try {
        const files = await Promise.all([
          previewBytes(`${cueBase(previous.id)}/preview`, abort.signal),
          previewBytes(`/api/sounds/${soundId}/preview?version=${version.id}`, abort.signal),
          previewBytes(`${cueBase(next.id)}/preview`, abort.signal)
        ]);
        player = new ChainPlayer({ previous: files[0], voice: files[1], next: files[2] });
        sound = 'ready';
      } catch {
        if (!abort.signal.aborted) sound = 'failed';
      }
    })();

    let frame: number;
    const follow = () => {
      if (playing && player) position = player.positionMs;
      frame = requestAnimationFrame(follow);
    };
    follow();
    return () => {
      abort.abort();
      cancelAnimationFrame(frame);
      player?.close();
    };
  });
</script>

<section class="flow" aria-label={t('voice_mix.heading')}>
  <h2>{t('voice_mix.heading')}</h2>
  {#if unreadable}
    <Notice kind="warning">{t('voice_mix.unreadable')}</Notice>
  {:else if !chain || !current || !heard}
    <p class="muted" role="status">{t('voice_mix.loading')}</p>
  {:else}
    <ul class="list-plain">
      <li>
        {t('voice_mix.outro')} :
        <strong>
          {chain.previous.outroStartMs === null
            ? t('voice_mix.unset')
            : preciseTime(chain.previous.outroStartMs)}
        </strong>
        <span class="muted">({previous.label})</span>
      </li>
      <li>
        {t('voice_mix.intro')} :
        <strong>
          {chain.next.introEndMs === null
            ? t('voice_mix.unset')
            : preciseTime(chain.next.introEndMs)}
        </strong>
        <span class="muted">({next.label})</span>
      </li>
    </ul>
    {#if chain.previous.outroStartMs === null || chain.next.introEndMs === null}
      <p class="muted">{t('voice_mix.cues_hint')}</p>
    {/if}

    <TimeField
      label={t('voice_mix.lead')}
      value={current.voiceLeadMs}
      onchange={(ms) => (lead = mixOf(chain!, ms, duck).voiceLeadMs)}
      onclear={() => (lead = null)}
    />
    {#if lead !== null}
      <button type="button" class="ghost" onclick={() => (lead = null)}>
        {t('voice_mix.reset')}
      </button>
    {/if}
    <p>
      {current.nextLeadMs
        ? t('voice_mix.next_overlap').replace('{time}', () => preciseTime(current.nextLeadMs))
        : t('voice_mix.next_after')}
    </p>
    <label>
      {t('voice_mix.duck')}
      <input
        type="range"
        min={minDuckDb}
        max="0"
        step="1"
        bind:value={duck}
        aria-valuetext={t('voice_mix.decibels').replace('{value}', () => String(duck))}
      />
      <span>{t('voice_mix.decibels').replace('{value}', () => String(duck))}</span>
    </label>
    {#if coversSinging(chain, current)}
      <Notice kind="warning">{t('voice_mix.covers_singing')}</Notice>
    {/if}

    {#if tooLong}
      <p class="muted">{t('voice_mix.too_long')}</p>
    {:else if sound !== 'ready'}
      <p class="muted" role="status">
        {t(sound === 'failed' ? 'voice_mix.sound_failed' : 'voice_mix.sound_preparing')}
      </p>
    {:else}
      <div class="row">
        {#each ['sequence', 'overlap'] as const as kind (kind)}
          <button type="button" class="secondary" onclick={() => void listen(kind)}>
            {#if playing === kind}
              <Square size={18} strokeWidth={1.5} aria-hidden="true" />
              {t('voice_mix.stop')}
            {:else}
              <Play size={18} strokeWidth={1.5} aria-hidden="true" />
              {t(`voice_mix.play_${kind}`)}
            {/if}
          </button>
        {/each}
        {#if playing}
          <span class="time">
            {preciseTime(Math.min(position, heard[playing].lengthMs))} /
            {preciseTime(heard[playing].lengthMs)}
          </span>
        {/if}
      </div>
    {/if}
    <p class="muted">{t('voice_mix.on_air')}</p>
    <p class="muted">{t('voice_mix.indicative')}</p>
  {/if}
</section>

<style>
  .time {
    font-variant-numeric: tabular-nums;
  }

  input[type='range'] {
    min-height: 44px;
    padding: 0;
    accent-color: var(--color-primary-strong);
  }
</style>
