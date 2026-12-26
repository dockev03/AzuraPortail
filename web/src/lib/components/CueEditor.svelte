<script lang="ts">
  import Pause from '@lucide/svelte/icons/pause';
  import Play from '@lucide/svelte/icons/play';
  import Redo2 from '@lucide/svelte/icons/redo-2';
  import Undo2 from '@lucide/svelte/icons/undo-2';
  import ZoomIn from '@lucide/svelte/icons/zoom-in';
  import ZoomOut from '@lucide/svelte/icons/zoom-out';
  import { onMount, untrack } from 'svelte';
  import { finePeaks } from '#lib/api.ts';
  import {
    airedMs,
    cueBase,
    cueKeys,
    cueSheet,
    endOf,
    gainNotice,
    isFade,
    markerMs,
    place,
    problemOf,
    startOf,
    stateOf,
    type CueKey,
    type CuePoints,
    type CueSheet
  } from '#lib/cues.ts';
  import {
    change,
    fadeAt,
    finePeakMs,
    preciseTime,
    redo,
    sameEdit,
    scroll,
    startHistory,
    undo,
    zoom
  } from '#lib/edits.ts';
  import Notice from '#lib/components/Notice.svelte';
  import TimeField from '#lib/components/TimeField.svelte';
  import Waveform, { type Dragged, type Marker } from '#lib/components/Waveform.svelte';
  import { errorMessage, t } from '#lib/i18n/index.ts';

  interface Props {
    id: string;
    title: string;
    initial: CueSheet;
    canWrite: boolean;
    busy: boolean;
    onsave: (points: CuePoints, seen: CuePoints) => void;
    onclose: () => void;
  }

  let { id, title, initial, canWrite, busy, onsave, onclose }: Props = $props();

  const base = untrack(() => cueBase(id));
  const length = untrack(() => initial.lengthMs);
  /** Deux points au même endroit restent séparés. */
  const rows: Record<CueKey, number> = {
    cueInMs: 0,
    cueOutMs: 0,
    fadeInMs: 1,
    fadeOutMs: 1,
    introEndMs: 2,
    outroStartMs: 2,
    startNextMs: 3
  };

  let sheet = $state.raw(untrack(() => initial));
  let history = $state.raw(startHistory(untrack(() => initial.points)));
  const points = $derived(history.now);
  let peaks = $state.raw<Uint8Array>();
  let view = $state.raw({ fromMs: 0, spanMs: length });
  let dragged = $state<Dragged>();
  let position = $state(untrack(() => startOf(initial.points)));
  let paused = $state(true);
  let audio = $state<HTMLAudioElement>();

  const locked = $derived(!canWrite || sheet.error !== null);
  const problem = $derived(problemOf(points, length));
  const gain = $derived(gainNotice(sheet, points));
  const shown = $derived(
    dragged ? place(points, dragged.key as CueKey, dragged.ms, length) : points
  );
  const markers = $derived(
    cueKeys.flatMap<Marker>((key) => {
      const ms = markerMs(points, key, length);
      return ms === null
        ? []
        : [{ key, label: t(`cues.${key}`), tag: t(`cues.${key}_short`), ms, row: rows[key] }];
    })
  );
  const heard = $derived({
    startMs: startOf(points),
    endMs: endOf(points, length),
    cuts: [],
    fadeInMs: points.fadeInMs ?? 0,
    fadeOutMs: points.fadeOutMs ?? 0
  });
  const decibels = (value: number | null) =>
    (value ?? 0).toLocaleString('fr-FR', { signDisplay: 'exceptZero' });

  const apply = (next: CuePoints) => (history = change(history, next));

  function seek(ms: number) {
    position = Math.min(Math.max(ms, 0), length);
    if (audio) audio.currentTime = position / 1000;
  }

  function toggle() {
    if (!audio) return;
    if (!paused) return audio.pause();
    // Toujours placé : à l'ouverture, le lecteur est encore au début du fichier.
    seek(position < heard.startMs || position >= heard.endMs ? heard.startMs : position);
    void audio.play().catch(() => (paused = true));
  }

  function shortcut(event: KeyboardEvent) {
    // Un champ garde son propre annuler.
    if (!(event.ctrlKey || event.metaKey) || event.target instanceof HTMLInputElement) return;
    const key = event.key.toLowerCase();
    if (locked || (key !== 'z' && key !== 'y')) return;
    event.preventDefault();
    history = key === 'y' || event.shiftKey ? redo(history) : undo(history);
  }

  onMount(() => {
    let closed = false;
    void (async () => {
      // Le worker copie le titre depuis AzuraCast ; les champs servent déjà.
      for (let attempt = 0; attempt < 150 && !closed; attempt++) {
        try {
          const fine = await finePeaks(base);
          if (fine) {
            peaks = fine;
            break;
          }
        } catch {
          break;
        }
        await new Promise((resolve) => setTimeout(resolve, 2000));
      }
      // Le volume est mesuré avec la forme d'onde. Les points déjà lus restent la référence.
      const fresh = await cueSheet(id).catch(() => null);
      if (closed) return;
      if (fresh) sheet = { ...fresh, points: sheet.points, error: sheet.error };
      if (!peaks) sheet = { ...sheet, sound: 'unreadable' };
    })();

    let frame: number;
    const follow = () => {
      if (audio && !paused) {
        const now = audio.currentTime * 1000;
        if (now >= heard.endMs) {
          audio.pause();
          position = heard.endMs;
        } else {
          position = now;
          audio.volume = fadeAt(heard, now);
          if (now < view.fromMs || now > view.fromMs + view.spanMs)
            view = scroll({ ...view, fromMs: now }, length);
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
  class="card editor"
  aria-label={t('cues.heading').replace('{title}', () => title)}
  onkeydown={shortcut}
>
  <h2>{t('cues.heading').replace('{title}', () => title)}</h2>
  {#if sheet.error}
    <Notice kind="warning">
      {errorMessage(sheet.error)}
      {t('cues.stale')}
    </Notice>
  {/if}

  <div class="row">
    {#if peaks}
      <button
        type="button"
        class="round"
        aria-label={t(paused ? 'cues.play' : 'edit.pause')}
        onclick={toggle}
      >
        {#if paused}
          <Play size={18} strokeWidth={1.5} aria-hidden="true" />
        {:else}
          <Pause size={18} strokeWidth={1.5} aria-hidden="true" />
        {/if}
      </button>
      <span class="time">{preciseTime(position)}</span>
    {/if}
    <span class="muted">
      {t('cues.aired')
        .replace('{time}', () => preciseTime(Math.max(airedMs(shown, length), 0)))
        .replace('{length}', () => preciseTime(length))}
    </span>
    <span class="tools">
      <button
        type="button"
        class="ghost round"
        aria-label={t('edit.undo')}
        disabled={locked || history.past.length === 0}
        onclick={() => (history = undo(history))}
      >
        <Undo2 size={18} strokeWidth={1.5} aria-hidden="true" />
      </button>
      <button
        type="button"
        class="ghost round"
        aria-label={t('edit.redo')}
        disabled={locked || history.future.length === 0}
        onclick={() => (history = redo(history))}
      >
        <Redo2 size={18} strokeWidth={1.5} aria-hidden="true" />
      </button>
      {#if peaks}
        <button
          type="button"
          class="ghost round"
          aria-label={t('edit.zoom_out')}
          disabled={view.spanMs >= length}
          onclick={() => (view = zoom(view, 0.5, position, length))}
        >
          <ZoomOut size={18} strokeWidth={1.5} aria-hidden="true" />
        </button>
        <button
          type="button"
          class="ghost round"
          aria-label={t('edit.zoom_in')}
          onclick={() => (view = zoom(view, 2, position, length))}
        >
          <ZoomIn size={18} strokeWidth={1.5} aria-hidden="true" />
        </button>
      {/if}
    </span>
  </div>

  {#if peaks}
    <Waveform
      {peaks}
      peakMs={finePeakMs}
      {length}
      {position}
      removed={[
        { startMs: 0, endMs: startOf(shown) },
        { startMs: endOf(shown, length), endMs: length }
      ]}
      {markers}
      rows={4}
      disabled={locked}
      bind:view
      bind:dragged
      onseek={seek}
      onmove={(key, ms) => apply(place(points, key as CueKey, ms, length))}
    />
    <audio
      bind:this={audio}
      preload="metadata"
      src="{base}/preview"
      onplay={() => (paused = false)}
      onpause={() => (paused = true)}
    ></audio>
  {:else}
    <p class="muted" role="status">
      {t(sheet.sound === 'unreadable' ? 'cues.unreadable' : 'cues.preparing')}
    </p>
  {/if}

  <ul class="list-plain">
    {#each cueKeys as key (key)}
      {const state = $derived(stateOf(sheet, points, key))}
      <li>
        <fieldset disabled={locked}>
          <legend>{t(`cues.${key}`)}</legend>
          <TimeField
            label={t(isFade(key) ? 'cues.duration' : 'cues.time')}
            value={points[key]}
            onchange={(ms) =>
              apply(
                isFade(key)
                  ? { ...points, [key]: Math.min(Math.max(ms, 0), 30_000) }
                  : place(points, key, ms, length)
              )}
            onclear={() => apply({ ...points, [key]: null })}
          />
          {#if peaks}
            <button
              type="button"
              class="ghost"
              aria-label="{t(`cues.${key}`)} : {t('cues.here')}"
              onclick={() => apply(place(points, key, position, length))}
            >
              {t('cues.here')}
            </button>
          {/if}
          <button
            type="button"
            class="ghost"
            aria-label="{t(`cues.${key}`)} : {t('cues.clear')}"
            disabled={points[key] === null}
            onclick={() => apply({ ...points, [key]: null })}
          >
            {t('cues.clear')}
          </button>
        </fieldset>
        <small class={{ muted: state !== 'limited' && state !== 'unknown' }}>
          {t(`cues.state_${state}`)}
        </small>
      </li>
    {/each}
  </ul>

  {#if problem}
    <Notice kind="warning">{t(`cues.problem_${problem}`)}</Notice>
  {/if}
  {#if gain}
    <Notice kind="warning">
      {t(`cues.gain_${gain}`).replace('{gain}', () =>
        decibels(gain === 'kept' ? sheet.amplifyDb : sheet.gainDb)
      )}
    </Notice>
  {/if}
  <small class="muted">{t('cues.hint')}</small>
  <div class="row">
    {#if canWrite}
      <button
        type="button"
        disabled={busy ||
          locked ||
          problem !== undefined ||
          gain === 'measuring' ||
          sameEdit(points, sheet.points)}
        onclick={() => onsave(points, sheet.points)}
      >
        {t('cues.save')}
      </button>
    {/if}
    <button type="button" class="ghost" onclick={onclose}>{t('common.close')}</button>
  </div>
</section>

<style>
  .editor {
    display: grid;
    gap: 0.75rem;
    min-width: 0;
  }

  .round {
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

  ul {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(min(100%, 27rem), 1fr));
    gap: 1rem 1.5rem;
  }

  fieldset {
    display: flex;
    flex-wrap: wrap;
    align-items: flex-end;
    gap: 0.5rem;
    min-width: 0;
    margin: 0;
    padding: 0;
    border: 0;
  }

  legend {
    padding: 0;
    font-weight: 600;
  }
</style>
