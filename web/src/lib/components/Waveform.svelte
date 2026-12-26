<script lang="ts" module>
  /** Un point posé sur la forme d'onde. */
  export interface Marker {
    key: string;
    label: string;
    ms: number;
    /** Rang de la poignée, à partir du haut : deux points au même endroit restent séparés. */
    row: number;
    min?: number;
    max?: number;
    /** Écrit à côté de la poignée. */
    tag?: string;
  }

  export interface Dragged {
    key: string;
    ms: number;
  }
</script>

<script lang="ts">
  import { preciseTime, scroll, visiblePeaks, type Cut, type View } from '#lib/edits.ts';
  import { t } from '#lib/i18n/index.ts';

  interface Props {
    peaks: Uint8Array;
    /** Durée d'une crête. */
    peakMs: number;
    length: number;
    position: number;
    /** Parties qui ne s'entendront pas. */
    removed: Cut[];
    markers: Marker[];
    rows?: number;
    disabled?: boolean;
    view: View;
    /** Point tenu par le doigt ou la souris : un seul changement dans l'historique, au lâcher. */
    dragged?: Dragged;
    onseek: (ms: number) => void;
    onmove: (key: string, ms: number) => void;
  }

  let {
    peaks,
    peakMs,
    length,
    position,
    removed,
    markers,
    rows = 2,
    disabled = false,
    view = $bindable(),
    dragged = $bindable(),
    onseek,
    onmove
  }: Props = $props();

  const barCount = 200;
  let wave = $state<HTMLDivElement>();
  // À l'échelle du son : un enregistrement faible reste lisible.
  const loudest = $derived(peaks.reduce((max, peak) => Math.max(max, peak), 1) / 255);
  const bars = $derived(visiblePeaks(peaks, peakMs, view, barCount).map((peak) => peak / loudest));
  const x = (ms: number) => ((ms - view.fromMs) / view.spanMs) * 100;
  const visible = (ms: number) => ms >= view.fromMs && ms <= view.fromMs + view.spanMs;
  const hidden = $derived(
    removed.filter((c) => c.endMs > view.fromMs && c.startMs < view.fromMs + view.spanMs)
  );
  const shown = $derived(
    markers
      .map((marker) => (marker.key === dragged?.key ? { ...marker, ms: dragged.ms } : marker))
      .filter((marker) => visible(marker.ms))
  );

  const timeAt = (event: PointerEvent) => {
    const box = wave!.getBoundingClientRect();
    const ratio = Math.min(Math.max((event.clientX - box.left) / box.width, 0), 1);
    return view.fromMs + ratio * view.spanMs;
  };

  const within = (marker: Marker, ms: number) =>
    Math.min(Math.max(ms, marker.min ?? 0), marker.max ?? length);

  function step(event: KeyboardEvent, marker: Marker) {
    const steps: Record<string, number> = {
      ArrowLeft: -100,
      ArrowDown: -100,
      ArrowRight: 100,
      ArrowUp: 100,
      PageDown: -1000,
      PageUp: 1000
    };
    const ms = steps[event.key];
    if (ms === undefined || disabled) return;
    event.preventDefault();
    onmove(marker.key, marker.ms + (event.shiftKey ? ms / 10 : ms));
  }
</script>

<div class="wave" bind:this={wave} style:--rows={rows}>
  <svg viewBox="0 0 {barCount} 2" preserveAspectRatio="none" aria-hidden="true">
    {#each bars as height, i (i)}
      <rect
        x={i + 0.1}
        y={1 - Math.max(height, 0.02)}
        width="0.8"
        height={2 * Math.max(height, 0.02)}
      />
    {/each}
  </svg>
  {#each hidden as cut, i (i)}
    <span
      class="removed"
      style:left="{Math.max(x(cut.startMs), 0)}%"
      style:right="{Math.max(100 - x(cut.endMs), 0)}%"
    ></span>
  {/each}
  <input
    type="range"
    min={view.fromMs}
    max={view.fromMs + view.spanMs}
    step="10"
    value={position}
    aria-label={t('edit.position')}
    aria-valuetext={preciseTime(position)}
    oninput={(event) => onseek(event.currentTarget.valueAsNumber)}
  />
  {#if visible(position)}
    <span class="head" style:left="{x(position)}%"></span>
  {/if}
  <!-- Les traits d'abord : aucun ne barre l'étiquette d'un autre point. -->
  {#each shown as marker (marker.key)}
    <span class="line" style:left="{x(marker.ms)}%"></span>
  {/each}
  {#each shown as marker (marker.key)}
    <div
      class={['edge', { disabled }]}
      style:left="{x(marker.ms)}%"
      style:--row={marker.row}
      role="slider"
      tabindex={disabled ? -1 : 0}
      aria-label={marker.label}
      aria-disabled={disabled}
      aria-valuemin={0}
      aria-valuemax={length}
      aria-valuenow={marker.ms}
      aria-valuetext={preciseTime(marker.ms)}
      onkeydown={(event) => step(event, marker)}
      onpointerdown={(event) => {
        if (disabled) return;
        event.currentTarget.setPointerCapture(event.pointerId);
        dragged = { key: marker.key, ms: marker.ms };
      }}
      onpointermove={(event) => {
        if (dragged?.key === marker.key)
          dragged = { key: marker.key, ms: within(marker, timeAt(event)) };
      }}
      onpointerup={() => {
        if (dragged) onmove(dragged.key, dragged.ms);
        dragged = undefined;
      }}
      onpointercancel={() => (dragged = undefined)}
    >
      {#if marker.tag}
        <span class={['tag', { before: x(marker.ms) > 75 }]} aria-hidden="true">{marker.tag}</span>
      {/if}
    </div>
  {/each}
</div>
{#if view.spanMs < length}
  <input
    class="scroll"
    type="range"
    min="0"
    max={length - view.spanMs}
    step="10"
    value={view.fromMs}
    aria-label={t('edit.scroll')}
    aria-valuetext={preciseTime(view.fromMs)}
    oninput={(event) =>
      (view = scroll({ ...view, fromMs: event.currentTarget.valueAsNumber }, length))}
  />
{/if}

<style>
  /* La marge laisse la place aux poignées, qui débordent à chaque bout. */
  .wave {
    position: relative;
    height: max(120px, var(--rows) * 44px);
    margin-inline: 22px;
  }

  svg {
    width: 100%;
    height: 100%;
    fill: var(--color-primary-strong);
  }

  .removed {
    position: absolute;
    inset-block: 0;
    background: color-mix(in srgb, var(--surface-1) 75%, transparent);
    background-image: repeating-linear-gradient(
      45deg,
      transparent 0 6px,
      var(--text-muted) 6px 7px
    );
    pointer-events: none;
  }

  .head,
  .line {
    position: absolute;
    inset-block: 0;
    width: 2px;
    margin-inline-start: -1px;
    background: var(--text);
    pointer-events: none;
  }

  .line {
    background: var(--color-accent-text);
  }

  .wave input {
    position: absolute;
    inset: 0;
    width: 100%;
    height: 100%;
    margin: 0;
    padding: 0;
    opacity: 0;
    cursor: text;
  }

  .wave:has(input:focus-visible) {
    outline: 2px solid var(--color-accent-text);
    outline-offset: 2px;
  }

  /* 44 px sous le doigt, un trait fin à l'œil. */
  .edge {
    position: absolute;
    top: calc(100% / var(--rows) * var(--row));
    display: grid;
    width: 44px;
    height: calc(100% / var(--rows));
    margin-inline-start: -22px;
    place-items: center;
    cursor: ew-resize;
    touch-action: none;
  }

  .edge.disabled {
    cursor: default;
  }

  .edge::after {
    width: 16px;
    height: 24px;
    border: 2px solid var(--surface-1);
    border-radius: var(--radius-control);
    background: var(--color-accent-text);
    content: '';
    grid-area: 1 / 1;
  }

  .tag {
    position: absolute;
    left: 34px;
    padding: 0.1em 0.5em;
    border-radius: var(--radius-control);
    background: var(--surface-1);
    color: var(--text);
    font-size: 0.8rem;
    pointer-events: none;
    white-space: nowrap;
  }

  .tag.before {
    right: 34px;
    left: auto;
  }

  .scroll {
    width: 100%;
    padding: 0;
    accent-color: var(--color-primary-strong);
  }
</style>
