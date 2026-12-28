<script lang="ts">
  import Pause from '@lucide/svelte/icons/pause';
  import Play from '@lucide/svelte/icons/play';
  import type { Sound, SoundVersion } from '#lib/api.ts';
  import { bars, duration } from '#lib/audio.ts';
  import { t } from '#lib/i18n/index.ts';

  let {
    sound,
    version,
    source = `/api/sounds/${sound.id}/preview`,
    markers = [],
    time = $bindable(0)
  }: {
    sound: Pick<Sound, 'id' | 'title'>;
    version: Pick<SoundVersion, 'id' | 'peaks' | 'durationMs'>;
    /** Route d'écoute : un spot a la sienne, réservée à qui voit les campagnes. */
    source?: string;
    /** Remarques à repérer sur la forme d'onde, en pour cent. */
    markers?: number[];
    /** Position d'écoute, en secondes. */
    time?: number;
  } = $props();

  let paused = $state(true);
  let audio = $state<HTMLAudioElement>();

  const heights = $derived(bars(version.peaks ?? '', 80));
  const length = $derived((version.durationMs ?? 0) / 1000);
  const label = (key: 'sounds.play' | 'sounds.pause' | 'sounds.position') =>
    t(key).replace('{title}', () => sound.title);
  const toggle = () => (paused ? void audio?.play() : audio?.pause());

  /** Écoute à partir d'un instant donné. */
  export function play(seconds: number) {
    if (!audio) return;
    audio.currentTime = seconds;
    time = seconds;
    void audio.play();
  }
</script>

<div class="player">
  <button
    type="button"
    class="play"
    aria-label={label(paused ? 'sounds.play' : 'sounds.pause')}
    onclick={toggle}
  >
    {#if paused}
      <Play size={18} strokeWidth={1.5} aria-hidden="true" />
    {:else}
      <Pause size={18} strokeWidth={1.5} aria-hidden="true" />
    {/if}
  </button>
  <div class="wave">
    <svg viewBox="0 0 {heights.length} 2" preserveAspectRatio="none" aria-hidden="true">
      {#each heights as height, i (i)}
        <rect
          class={{ done: i / heights.length < time / length }}
          x={i + 0.15}
          y={1 - Math.max(height, 0.05)}
          width="0.7"
          height={2 * Math.max(height, 0.05)}
        />
      {/each}
    </svg>
    {#each markers as marker, i (i)}
      <span class="marker" style:left="{marker}%" aria-hidden="true"></span>
    {/each}
    <!-- Invisible mais actif : la position se règle au doigt, à la souris ou au clavier. -->
    <input
      type="range"
      min="0"
      max={length}
      step="0.1"
      aria-label={label('sounds.position')}
      bind:value={time}
      oninput={() => {
        if (audio) audio.currentTime = time;
      }}
    />
  </div>
  <span class="muted">{duration(time * 1000)} / {duration(version.durationMs ?? 0)}</span>
  <audio
    bind:this={audio}
    preload="none"
    src="{source}?version={version.id}"
    onplay={() => (paused = false)}
    onpause={() => (paused = true)}
    ontimeupdate={() => (time = audio?.currentTime ?? 0)}
  ></audio>
</div>

<style>
  .player {
    display: flex;
    flex: 1 1 100%;
    align-items: center;
    gap: 0.75rem;
  }

  .play {
    flex: none;
    width: 44px;
    height: 44px;
    padding: 0;
    border-radius: 50%;
  }

  .wave {
    position: relative;
    flex: 1;
    height: 44px;
    min-width: 0;
  }

  svg {
    width: 100%;
    height: 100%;
    fill: color-mix(in srgb, var(--color-primary) 45%, var(--surface-1));
  }

  rect.done {
    fill: var(--color-primary-strong);
  }

  input {
    position: absolute;
    inset: 0;
    width: 100%;
    padding: 0;
    opacity: 0;
    cursor: pointer;
  }

  .wave:focus-within {
    outline: 2px solid var(--color-accent-text);
    outline-offset: 2px;
  }

  .marker {
    position: absolute;
    top: 0;
    bottom: 0;
    width: 2px;
    background: var(--state-soon);
  }

  .player > span {
    flex: none;
    font-variant-numeric: tabular-nums;
  }
</style>
