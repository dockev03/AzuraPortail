<script lang="ts">
  import Pause from '@lucide/svelte/icons/pause';
  import Play from '@lucide/svelte/icons/play';
  import Redo2 from '@lucide/svelte/icons/redo-2';
  import Undo2 from '@lucide/svelte/icons/undo-2';
  import ZoomIn from '@lucide/svelte/icons/zoom-in';
  import ZoomOut from '@lucide/svelte/icons/zoom-out';
  import { onMount, untrack } from 'svelte';
  import { finePeaks, type SoundVersion } from '#lib/api.ts';
  import {
    change,
    fadeAt,
    finePeakMs,
    keptMs,
    maxFadeMs,
    playableAt,
    preciseTime,
    problemOf,
    redo,
    sameEdit,
    scroll,
    startHistory,
    tidy,
    undo,
    visiblePeaks,
    wholeSound,
    zoom,
    type SoundEdit
  } from '#lib/edits.ts';
  import Notice from '#lib/components/Notice.svelte';
  import TimeField from '#lib/components/TimeField.svelte';
  import { t } from '#lib/i18n/index.ts';

  interface Props {
    /** Route du son : `/api/sounds/{id}`, ou celle d'un spot ou d'un jingle. */
    base: string;
    title: string;
    /** L'original : les points le visent toujours. */
    original: SoundVersion;
    /** Points de la dernière découpe, pour la reprendre. */
    saved: SoundEdit | null;
    /** Points affichés à l'ouverture. Par défaut, le son entier. */
    initial: SoundEdit | null;
    disabled: boolean;
    onsave: (edit: SoundEdit) => void;
    onclose: () => void;
    /** Ce que devient le résultat. Par défaut : une version à choisir. */
    hint?: string;
  }

  let { base, title, original, saved, initial, disabled, onsave, onclose, hint }: Props = $props();

  const barCount = 200;
  const length = untrack(() => original.durationMs ?? 0);
  const whole = wholeSound(length);

  let history = $state.raw(startHistory(untrack(() => initial ?? whole)));
  const edit = $derived(history.now);
  let view = $state.raw({ fromMs: 0, spanMs: length });
  let position = $state(untrack(() => history.now.startMs));
  let paused = $state(true);
  /** Début d'une coupe en cours de pose. */
  let mark = $state<number>();
  /** Bord tenu par le doigt ou la souris : un seul changement dans l'historique, au lâcher. */
  let dragged = $state<{ edge: 'startMs' | 'endMs'; ms: number }>();
  let audio = $state<HTMLAudioElement>();
  let wave = $state<HTMLDivElement>();

  // La forme d'onde ordinaire s'affiche tout de suite, la fine la remplace dès qu'elle est là.
  let peaks = $state.raw(
    untrack(() => Uint8Array.from(atob(original.peaks ?? ''), (char) => char.charCodeAt(0)))
  );
  let peakMs = $state(untrack(() => length / Math.max(peaks.length, 1)));

  const shown = $derived<SoundEdit>(dragged ? { ...edit, [dragged.edge]: dragged.ms } : edit);
  // À l'échelle du son : un enregistrement faible reste lisible.
  const loudest = $derived(peaks.reduce((max, peak) => Math.max(max, peak), 1) / 255);
  const bars = $derived(visiblePeaks(peaks, peakMs, view, barCount).map((peak) => peak / loudest));
  const problem = $derived(problemOf(edit));
  const x = (ms: number) => ((ms - view.fromMs) / view.spanMs) * 100;
  const visible = (ms: number) => ms >= view.fromMs && ms <= view.fromMs + view.spanMs;
  const removed = $derived(
    [
      { startMs: 0, endMs: shown.startMs },
      ...shown.cuts,
      { startMs: shown.endMs, endMs: length },
      ...(mark === undefined
        ? []
        : [{ startMs: Math.min(mark, position), endMs: Math.max(mark, position) }])
    ].filter((c) => c.endMs > view.fromMs && c.startMs < view.fromMs + view.spanMs)
  );

  const apply = (next: Partial<SoundEdit>) =>
    (history = change(history, tidy({ ...edit, ...next }, length)));

  function seek(ms: number) {
    position = Math.min(Math.max(ms, 0), length);
    if (audio) audio.currentTime = position / 1000;
  }

  function toggle() {
    if (!audio) return;
    if (!paused) return audio.pause();
    seek(playableAt(edit, position) ?? edit.startMs);
    void audio.play().catch(() => (paused = true));
  }

  const timeAt = (event: PointerEvent) => {
    const box = wave!.getBoundingClientRect();
    const ratio = Math.min(Math.max((event.clientX - box.left) / box.width, 0), 1);
    return view.fromMs + ratio * view.spanMs;
  };

  function finishCut() {
    if (mark === undefined) return;
    apply({ cuts: [...edit.cuts, { startMs: mark, endMs: position }] });
    mark = undefined;
  }

  const setCut = (index: number, cut: Partial<{ startMs: number; endMs: number }>) =>
    apply({ cuts: edit.cuts.map((c, i) => (i === index ? { ...c, ...cut } : c)) });

  function edgeKey(event: KeyboardEvent, edge: 'startMs' | 'endMs') {
    const steps: Record<string, number> = {
      ArrowLeft: -100,
      ArrowDown: -100,
      ArrowRight: 100,
      ArrowUp: 100,
      PageDown: -1000,
      PageUp: 1000
    };
    const step = steps[event.key];
    if (step === undefined) return;
    event.preventDefault();
    apply({ [edge]: edit[edge] + (event.shiftKey ? step / 10 : step) });
  }

  function shortcut(event: KeyboardEvent) {
    // Un champ garde son propre annuler.
    if (!(event.ctrlKey || event.metaKey) || event.target instanceof HTMLInputElement) return;
    const key = event.key.toLowerCase();
    if (key !== 'z' && key !== 'y') return;
    event.preventDefault();
    history = key === 'y' || event.shiftKey ? redo(history) : undo(history);
  }

  onMount(() => {
    let closed = false;
    void (async () => {
      // Un son d'avant la découpe : le worker la prépare, l'écran sert déjà.
      for (let attempt = 0; attempt < 30 && !closed; attempt++) {
        const fine = await finePeaks(base).catch(() => null);
        if (fine) {
          peaks = fine;
          peakMs = finePeakMs;
          return;
        }
        await new Promise((resolve) => setTimeout(resolve, 2000));
      }
    })();

    let frame: number;
    const follow = () => {
      if (audio && !paused) {
        const now = audio.currentTime * 1000;
        const next = playableAt(edit, now);
        if (next === undefined) {
          audio.pause();
          position = edit.endMs;
        } else {
          if (next > now + 1) audio.currentTime = next / 1000;
          position = next;
          audio.volume = fadeAt(edit, next);
          if (!visible(next)) view = scroll({ ...view, fromMs: next }, length);
        }
      }
      frame = requestAnimationFrame(follow);
    };
    follow();
    return () => {
      closed = true;
      cancelAnimationFrame(frame);
    };
  });
</script>

<!-- Le raccourci vaut pour tout l'éditeur, quel que soit le bouton actif. -->
<!-- svelte-ignore a11y_no_noninteractive_element_interactions -->
<section
  class="editor"
  aria-label={t('edit.heading').replace('{title}', () => title)}
  onkeydown={shortcut}
>
  <div class="row">
    <button
      type="button"
      class="play"
      aria-label={t(paused ? 'edit.play' : 'edit.pause')}
      onclick={toggle}
    >
      {#if paused}
        <Play size={18} strokeWidth={1.5} aria-hidden="true" />
      {:else}
        <Pause size={18} strokeWidth={1.5} aria-hidden="true" />
      {/if}
    </button>
    <span class="time">{preciseTime(position)}</span>
    <span class="muted">{t('edit.kept').replace('{time}', () => preciseTime(keptMs(edit)))}</span>
    <span class="tools">
      <button
        type="button"
        class="ghost icon"
        aria-label={t('edit.undo')}
        disabled={history.past.length === 0}
        onclick={() => (history = undo(history))}
      >
        <Undo2 size={18} strokeWidth={1.5} aria-hidden="true" />
      </button>
      <button
        type="button"
        class="ghost icon"
        aria-label={t('edit.redo')}
        disabled={history.future.length === 0}
        onclick={() => (history = redo(history))}
      >
        <Redo2 size={18} strokeWidth={1.5} aria-hidden="true" />
      </button>
      <button
        type="button"
        class="ghost icon"
        aria-label={t('edit.zoom_out')}
        disabled={view.spanMs >= length}
        onclick={() => (view = zoom(view, 0.5, position, length))}
      >
        <ZoomOut size={18} strokeWidth={1.5} aria-hidden="true" />
      </button>
      <button
        type="button"
        class="ghost icon"
        aria-label={t('edit.zoom_in')}
        onclick={() => (view = zoom(view, 2, position, length))}
      >
        <ZoomIn size={18} strokeWidth={1.5} aria-hidden="true" />
      </button>
    </span>
  </div>

  <div class="wave" bind:this={wave}>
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
    {#each removed as cut, i (i)}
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
      oninput={(event) => seek(event.currentTarget.valueAsNumber)}
    />
    {#if visible(position)}
      <span class="head" style:left="{x(position)}%"></span>
    {/if}
    {#each ['startMs', 'endMs'] as const as edge (edge)}
      {#if visible(shown[edge])}
        <div
          class={['edge', edge]}
          style:left="{x(shown[edge])}%"
          role="slider"
          tabindex="0"
          aria-label={t(edge === 'startMs' ? 'edit.start' : 'edit.end')}
          aria-valuemin={0}
          aria-valuemax={length}
          aria-valuenow={shown[edge]}
          aria-valuetext={preciseTime(shown[edge])}
          onkeydown={(event) => edgeKey(event, edge)}
          onpointerdown={(event) => {
            event.currentTarget.setPointerCapture(event.pointerId);
            dragged = { edge, ms: edit[edge] };
          }}
          onpointermove={(event) => {
            if (!dragged) return;
            const ms = timeAt(event);
            dragged = {
              edge,
              ms: edge === 'startMs' ? Math.min(ms, edit.endMs) : Math.max(ms, edit.startMs)
            };
          }}
          onpointerup={() => {
            if (dragged) apply({ [edge]: dragged.ms });
            dragged = undefined;
          }}
          onpointercancel={() => (dragged = undefined)}
        ></div>
      {/if}
    {/each}
  </div>
  {#if view.spanMs < length}
    <input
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

  <div class="row">
    <button type="button" class="ghost" onclick={() => apply({ startMs: position })}>
      {t('edit.start_here')}
    </button>
    <button type="button" class="ghost" onclick={() => apply({ endMs: position })}>
      {t('edit.end_here')}
    </button>
    {#if mark === undefined}
      <button type="button" class="ghost" onclick={() => (mark = position)}>
        {t('edit.cut_from')}
      </button>
    {:else}
      <button type="button" disabled={mark === position} onclick={finishCut}>
        {t('edit.cut_to')}
      </button>
      <button type="button" class="ghost" onclick={() => (mark = undefined)}>
        {t('edit.cut_cancel')}
      </button>
    {/if}
  </div>

  <div class="fields">
    <TimeField
      label={t('edit.start')}
      value={edit.startMs}
      onchange={(startMs) => apply({ startMs })}
    />
    <TimeField label={t('edit.end')} value={edit.endMs} onchange={(endMs) => apply({ endMs })} />
    {#each ['fadeInMs', 'fadeOutMs'] as const as fade (fade)}
      <label>
        {t(fade === 'fadeInMs' ? 'edit.fade_in' : 'edit.fade_out')}
        <input
          type="number"
          min="0"
          max={maxFadeMs / 1000}
          step="0.1"
          value={edit[fade] / 1000}
          onchange={(event) => {
            apply({ [fade]: (event.currentTarget.valueAsNumber || 0) * 1000 });
            event.currentTarget.value = String(edit[fade] / 1000);
          }}
        />
      </label>
    {/each}
  </div>

  {#if edit.cuts.length > 0}
    <ol class="list-plain" aria-label={t('edit.cuts')}>
      {#each edit.cuts as cut, i (i)}
        <li class="fields">
          <TimeField
            label={t('edit.cut_start').replace('{n}', () => String(i + 1))}
            value={cut.startMs}
            onchange={(startMs) => setCut(i, { startMs })}
          />
          <TimeField
            label={t('edit.cut_end').replace('{n}', () => String(i + 1))}
            value={cut.endMs}
            onchange={(endMs) => setCut(i, { endMs })}
          />
          <button
            type="button"
            class="ghost"
            onclick={() => apply({ cuts: edit.cuts.filter((_, j) => j !== i) })}
          >
            {t('edit.cut_remove').replace('{n}', () => String(i + 1))}
          </button>
        </li>
      {/each}
    </ol>
  {/if}

  {#if problem}
    <Notice kind="warning">{t(`edit.problem_${problem}`)}</Notice>
  {/if}
  <small class="muted">{hint ?? t('edit.hint')}</small>
  <div class="row">
    <button
      type="button"
      disabled={disabled ||
        problem !== undefined ||
        sameEdit(edit, whole) ||
        (saved !== null && sameEdit(edit, saved))}
      onclick={() => onsave(edit)}
    >
      {t('edit.save')}
    </button>
    <button type="button" class="ghost" onclick={onclose}>{t('edit.close')}</button>
  </div>

  <audio
    bind:this={audio}
    preload="metadata"
    src="{base}/preview?version={original.id}"
    onplay={() => (paused = false)}
    onpause={() => (paused = true)}
  ></audio>
</section>

<style>
  .editor {
    display: grid;
    flex: 1 1 100%;
    gap: 0.75rem;
    min-width: 0;
    margin: 0;
  }

  .play,
  .icon {
    flex: none;
    width: 44px;
    height: 44px;
    padding: 0;
    border-radius: 50%;
  }

  .tools {
    display: flex;
    gap: 0.25rem;
    margin-inline-start: auto;
  }

  .time {
    font-size: 1.25rem;
    font-variant-numeric: tabular-nums;
  }

  /* La marge laisse la place aux poignées, qui débordent à chaque bout. */
  .wave {
    position: relative;
    height: 120px;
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

  .head {
    position: absolute;
    inset-block: 0;
    width: 2px;
    margin-inline-start: -1px;
    background: var(--text);
    pointer-events: none;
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

  /* 44 px sous le doigt, un trait fin à l'œil. Début en bas, fin en haut : jamais l'une sur l'autre. */
  .edge {
    position: absolute;
    width: 44px;
    height: 50%;
    margin-inline-start: -22px;
    cursor: ew-resize;
    touch-action: none;
  }

  .edge::before {
    position: absolute;
    left: 21px;
    width: 2px;
    height: 200%;
    background: var(--color-accent-text);
    content: '';
  }

  .edge::after {
    position: absolute;
    left: 14px;
    width: 16px;
    height: 24px;
    border-radius: var(--radius-control);
    background: var(--color-accent-text);
    content: '';
  }

  .startMs {
    bottom: 0;
  }

  .startMs::before,
  .startMs::after {
    bottom: 0;
  }

  .endMs {
    top: 0;
  }

  .endMs::before,
  .endMs::after {
    top: 0;
  }

  .fields {
    display: flex;
    flex-wrap: wrap;
    align-items: flex-end;
    gap: 0.75rem 1.5rem;
  }

  .fields input {
    width: 7em;
  }

  .editor > input {
    width: 100%;
    padding: 0;
    accent-color: var(--color-primary-strong);
  }
</style>
