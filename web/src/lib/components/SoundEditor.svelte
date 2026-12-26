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
    wholeSound,
    zoom,
    type SoundEdit
  } from '#lib/edits.ts';
  import Notice from '#lib/components/Notice.svelte';
  import TimeField from '#lib/components/TimeField.svelte';
  import Waveform, { type Dragged, type Marker } from '#lib/components/Waveform.svelte';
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

  const length = untrack(() => original.durationMs ?? 0);
  const whole = wholeSound(length);

  let history = $state.raw(startHistory(untrack(() => initial ?? whole)));
  const edit = $derived(history.now);
  let view = $state.raw({ fromMs: 0, spanMs: length });
  let position = $state(untrack(() => history.now.startMs));
  let paused = $state(true);
  /** Début d'une coupe en cours de pose. */
  let mark = $state<number>();
  let dragged = $state<Dragged>();
  let audio = $state<HTMLAudioElement>();

  // La forme d'onde ordinaire s'affiche tout de suite, la fine la remplace dès qu'elle est là.
  let peaks = $state.raw(
    untrack(() => Uint8Array.from(atob(original.peaks ?? ''), (char) => char.charCodeAt(0)))
  );
  let peakMs = $state(untrack(() => length / Math.max(peaks.length, 1)));

  const shown = $derived<SoundEdit>(dragged ? { ...edit, [dragged.key]: dragged.ms } : edit);
  const problem = $derived(problemOf(edit));
  const visible = (ms: number) => ms >= view.fromMs && ms <= view.fromMs + view.spanMs;
  const removed = $derived([
    { startMs: 0, endMs: shown.startMs },
    ...shown.cuts,
    { startMs: shown.endMs, endMs: length },
    ...(mark === undefined
      ? []
      : [{ startMs: Math.min(mark, position), endMs: Math.max(mark, position) }])
  ]);
  // Début en bas, fin en haut : jamais l'une sur l'autre.
  const markers = $derived<Marker[]>([
    { key: 'startMs', label: t('edit.start'), ms: edit.startMs, row: 1, max: edit.endMs },
    { key: 'endMs', label: t('edit.end'), ms: edit.endMs, row: 0, min: edit.startMs }
  ]);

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

  function finishCut() {
    if (mark === undefined) return;
    apply({ cuts: [...edit.cuts, { startMs: mark, endMs: position }] });
    mark = undefined;
  }

  const setCut = (index: number, cut: Partial<{ startMs: number; endMs: number }>) =>
    apply({ cuts: edit.cuts.map((c, i) => (i === index ? { ...c, ...cut } : c)) });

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

  <Waveform
    {peaks}
    {peakMs}
    {length}
    {position}
    {removed}
    {markers}
    bind:view
    bind:dragged
    onseek={seek}
    onmove={(edge, ms) => apply({ [edge]: ms })}
  />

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

  .fields {
    display: flex;
    flex-wrap: wrap;
    align-items: flex-end;
    gap: 0.75rem 1.5rem;
  }

  .fields input {
    width: 7em;
  }
</style>
