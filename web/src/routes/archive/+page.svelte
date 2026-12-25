<script lang="ts">
  import ChevronLeft from '@lucide/svelte/icons/chevron-left';
  import ChevronRight from '@lucide/svelte/icons/chevron-right';
  import Download from '@lucide/svelte/icons/download';
  import Pause from '@lucide/svelte/icons/pause';
  import Play from '@lucide/svelte/icons/play';
  import RefreshCw from '@lucide/svelte/icons/refresh-cw';
  import { goto, invalidateAll } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import {
    audioUrl,
    checkExtract,
    clip,
    clockAt,
    gapsOf,
    hoursOf,
    instantOf,
    isRepeated,
    placeIn,
    playable,
    shiftDate,
    type Span
  } from '#lib/archive.ts';
  import Empty from '#lib/components/Empty.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();

  let now = $state(Date.now());
  const day = $derived(data.day);
  const hours = $derived(hoursOf(day));
  const parts = $derived(playable(day));
  const gaps = $derived(gapsOf(day, now));
  const ongoing = $derived(gaps.find((gap) => gap.ongoing));

  /** Heure choisie, oubliée quand le jour change. */
  let chosen = $state<{ date: string; index: number }>();
  const index = $derived.by(() => {
    if (chosen?.date === day.date && chosen.index < hours.length) return chosen.index;
    // La dernière heure écoutable aujourd'hui, la première un autre jour.
    const wanted = day.date === day.today ? parts.at(-1) : parts[0];
    const found = hours.findIndex((hour) => wanted && clip(wanted, hour));
    if (day.date !== day.today || !wanted) return Math.max(found, 0);
    return Math.max(
      hours.findLastIndex((hour) => clip(wanted, hour)),
      0
    );
  });
  const hour = $derived(hours[index]);

  let position = $state<number>();
  const at = $derived(
    position !== undefined && position >= hour.start && position < hour.end
      ? position
      : (parts.map((part) => clip(part, hour)).find((part) => part !== null)?.start ?? hour.start)
  );

  // Ce que joue le lecteur : gardé tel quel quand la page se rafraîchit, pour ne pas couper l'écoute.
  let playing = $state<Span>();
  let paused = $state(true);
  let failure = $state('');
  let audio = $state<HTMLAudioElement>();

  let from = $state('');
  let to = $state('');
  const start = $derived(instantOf(day, index, from));
  const end = $derived(instantOf(day, index, to));
  const refusal = $derived(from && to ? checkExtract(parts, start, end) : null);
  const ready = $derived(Boolean(from && to) && refusal === null);

  const inHour = <T extends Span>(spans: T[]) =>
    spans.flatMap((span) => {
      const part = clip(span, hour);
      return part ? [{ ...span, ...part }] : [];
    });
  const span = (item: { start: string; end: string }): Span => ({
    start: Date.parse(item.start),
    end: Date.parse(item.end)
  });

  const blocks = $derived(inHour(day.blocks.map((block) => ({ ...block, ...span(block) }))));
  const landmarks = $derived(
    [
      ...inHour(day.plays.map((play) => ({ ...play, ...span(play) }))).map((play) => ({
        at: play.start,
        badge: play.kind ? t(`on_air.kind_${play.kind}`) : '',
        text: [play.artist, play.title].filter(Boolean).join(' - '),
        isGap: false
      })),
      ...day.markers
        .map((marker) => ({
          at: Date.parse(marker.at),
          badge: t('archive.marker'),
          text: marker.label ?? '',
          isGap: false
        }))
        .filter((marker) => marker.at >= hour.start && marker.at < hour.end),
      ...inHour(gaps).map((gap) => ({
        at: gap.start,
        badge: t('archive.gap'),
        text: `${gap.ongoing ? t('archive.ongoing') : t('archive.until').replace('{time}', () => clockAt(day, gap.end))} · ${t(`archive.cause_${gap.cause}`)}`,
        isGap: true
      }))
    ].sort((a, b) => a.at - b.at)
  );

  const style = (item: Span, bounds = hour) => {
    const { left, width } = placeIn(item, bounds);
    return `left: ${left}%; width: ${width}%`;
  };

  function stateOf(bounds: Span) {
    if (!day.files.some((file) => clip(span(file), bounds))) return 'empty';
    return gaps.some((gap) => clip(gap, bounds)) ? 'gap' : 'full';
  }

  const show = (date: string) => {
    if (date) void goto(resolve(`/archive?date=${date}`), { reset: false });
  };

  /** Change de position. Hors de ce qui est chargé, le lecteur s'arrête : rien ne se joue par surprise. */
  function seek(instant: number) {
    position = instant;
    failure = '';
    if (!audio || !playing) return;
    if (instant >= playing.start && instant < playing.end) {
      audio.currentTime = (instant - playing.start) / 1000;
    } else {
      audio.pause();
      playing = undefined;
    }
  }

  function toggle() {
    if (!audio) return;
    if (!paused) {
      audio.pause();
      return;
    }
    failure = '';
    if (!playing || at < playing.start || at >= playing.end) {
      const part = parts.find((candidate) => at >= candidate.start && at < candidate.end);
      const next = part && clip(part, hour);
      if (!next) {
        failure = t('archive.not_playable');
        return;
      }
      playing = next;
      position = at;
      audio.src = audioUrl(next);
      audio.currentTime = (at - next.start) / 1000;
    }
    audio.play().catch((cause: unknown) => {
      // Une pause demandée pendant le chargement n'est pas une panne.
      if (!(cause instanceof DOMException && cause.name === 'AbortError')) {
        failure = t('archive.play_failed');
      }
    });
  }

  // Le jour en cours s'allonge : on le relit sans toucher au lecteur.
  $effect(() => {
    if (day.date !== day.today) return;
    const timer = setInterval(() => {
      now = Date.now();
      void invalidateAll();
    }, 30_000);
    return () => clearInterval(timer);
  });
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('archive.heading'))}</title>
</svelte:head>

<main>
  <PageHeader
    title={t('archive.heading')}
    subtitle={t('archive.subtitle').replace('{days}', () => String(day.retentionDays))}
  />

  <div class="row">
    <button
      type="button"
      class="ghost"
      aria-label={t('archive.previous')}
      onclick={() => show(shiftDate(day.date, -1))}
    >
      <ChevronLeft size={18} strokeWidth={1.5} aria-hidden="true" />
    </button>
    <label>
      {t('archive.date')}
      <input
        type="date"
        value={day.date}
        max={day.today}
        onchange={(event) => show(event.currentTarget.value)}
      />
    </label>
    <button
      type="button"
      class="ghost"
      aria-label={t('archive.next')}
      disabled={day.date >= day.today}
      onclick={() => show(shiftDate(day.date, 1))}
    >
      <ChevronRight size={18} strokeWidth={1.5} aria-hidden="true" />
    </button>
    {#if day.date === day.today}
      <button
        type="button"
        class="ghost"
        onclick={() => {
          now = Date.now();
          void invalidateAll();
        }}
      >
        <RefreshCw size={18} strokeWidth={1.5} aria-hidden="true" />
        {t('archive.today')}
      </button>
    {/if}
  </div>

  {#if ongoing}
    <Notice kind="warning">
      {t('archive.interrupted')
        .replace('{time}', () => clockAt(day, ongoing.start))
        .replace('{cause}', () => t(`archive.cause_${ongoing.cause}`))}
    </Notice>
  {/if}

  {#if day.files.length === 0 && day.gaps.length === 0}
    <Empty text={t('archive.empty')} />
  {:else}
    {#if day.windows.length === 0}
      <Notice kind="warning">{t('archive.nothing_allowed')}</Notice>
    {/if}

    <section class="card">
      <h2>{t('archive.day')}</h2>
      <p class="muted">{t('archive.day_hint')}</p>
      <div class="hours">
        {#each hours as bounds, i (bounds.start)}
          <button
            type="button"
            class="hour"
            aria-pressed={i === index}
            aria-label="{clockAt(day, bounds.start).slice(0, 5)}{isRepeated(day, i)
              ? ` ${t('archive.repeated')}`
              : ''}, {t(`archive.state_${stateOf(bounds)}`)}"
            onclick={() => (chosen = { date: day.date, index: i })}
          >
            <span>
              {clockAt(day, bounds.start).slice(0, 5)}
              {#if isRepeated(day, i)}<small>{t('archive.repeated')}</small>{/if}
            </span>
            <span class="track small" aria-hidden="true">
              {#each parts
                .map((part) => clip(part, bounds))
                .filter((part) => part !== null) as part (part.start)}
                <i class="sound" style={style(part, bounds)}></i>
              {/each}
              {#each gaps
                .map((gap) => clip(gap, bounds))
                .filter((gap) => gap !== null) as gap, n (n)}
                <i class="gap" style={style(gap, bounds)}></i>
              {/each}
            </span>
          </button>
        {/each}
      </div>
    </section>

    <section class="card">
      <h2>{clockAt(day, hour.start).slice(0, 5)} – {clockAt(day, hour.end).slice(0, 5)}</h2>
      {#if blocks.length > 0}
        <p>
          {t('archive.programme')} :
          {#each blocks as block, i (block.start)}
            {i > 0 ? ', ' : ''}<strong>{block.show ?? t(`schedule.kind_${block.kind}`)}</strong>
            <span class="muted">{clockAt(day, block.start).slice(0, 5)}</span>
          {/each}
        </p>
      {/if}

      <div class="player">
        <button
          type="button"
          class="play"
          aria-label={t(paused ? 'archive.play' : 'archive.pause')}
          onclick={toggle}
        >
          {#if paused}
            <Play size={18} strokeWidth={1.5} aria-hidden="true" />
          {:else}
            <Pause size={18} strokeWidth={1.5} aria-hidden="true" />
          {/if}
        </button>
        <div class="track">
          {#each inHour(parts) as part (part.start)}
            <i class="sound" style={style(part)}></i>
          {/each}
          {#each inHour(gaps) as gap, i (i)}
            <i class="gap" style={style(gap)}></i>
          {/each}
          {#if ready && start !== null && end !== null}
            {#each inHour([{ start, end }]) as part (part.start)}
              <i class="extract" style={style(part)}></i>
            {/each}
          {/if}
          {#each landmarks.filter((landmark) => !landmark.isGap) as landmark, i (i)}
            <i class="mark" style={style({ start: landmark.at, end: landmark.at })}></i>
          {/each}
          <i class="cursor" style={style({ start: at, end: at })}></i>
          <!-- Invisible mais active : la position se règle au doigt, à la souris ou au clavier. -->
          <input
            type="range"
            min={hour.start}
            max={hour.end - 1000}
            step="1000"
            value={at}
            aria-label={t('archive.position')}
            aria-valuetext={clockAt(day, at)}
            oninput={(event) => seek(Number(event.currentTarget.value))}
          />
        </div>
        <output>{clockAt(day, at)}</output>
      </div>
      <audio
        bind:this={audio}
        preload="none"
        onplay={() => (paused = false)}
        onpause={() => (paused = true)}
        onerror={() => {
          if (playing) failure = t('archive.play_failed');
        }}
        ontimeupdate={() => {
          if (audio && playing && !audio.seeking) {
            position = playing.start + audio.currentTime * 1000;
          }
        }}
      ></audio>
      {#if failure}
        <Notice kind="error">{failure}</Notice>
      {/if}

      <h3>{t('archive.extract')}</h3>
      <p class="muted">{t('archive.extract_hint')}</p>
      <div class="row">
        <label>
          {t('archive.from')} <input type="time" step="1" bind:value={from} />
        </label>
        <button type="button" class="ghost" onclick={() => (from = clockAt(day, at))}>
          {t('archive.from_here')}
        </button>
        <label>
          {t('archive.to')} <input type="time" step="1" bind:value={to} />
        </label>
        <button type="button" class="ghost" onclick={() => (to = clockAt(day, at))}>
          {t('archive.to_here')}
        </button>
        {#if ready && start !== null && end !== null}
          <a class="button" href={audioUrl({ start, end }, true)} rel="external" download>
            <Download size={18} strokeWidth={1.5} aria-hidden="true" />
            {t('archive.download')}
          </a>
        {/if}
      </div>
      {#if refusal}
        <Notice kind="warning">{t(`archive.extract_${refusal}`)}</Notice>
      {/if}

      <h3>{t('archive.landmarks')}</h3>
      {#if landmarks.length === 0}
        <p class="muted">{t('archive.landmarks_empty')}</p>
      {:else}
        <ul class="landmarks">
          {#each landmarks as landmark, i (i)}
            <li class="row">
              <button type="button" class="ghost" onclick={() => seek(landmark.at)}>
                {clockAt(day, landmark.at)}
              </button>
              {#if landmark.badge}
                <span class={['badge', { wait: landmark.isGap }]}>{landmark.badge}</span>
              {/if}
              <span>{landmark.text}</span>
            </li>
          {/each}
        </ul>
      {/if}
    </section>
  {/if}
</main>

<style>
  .hours {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(5.5rem, 1fr));
    gap: 0.5rem;
  }

  .hour {
    display: grid;
    gap: 0.35rem;
    min-height: 44px;
    padding: 0.5rem;
    border: 2px solid transparent;
    background: var(--color-primary-soft);
    color: var(--text);
    text-align: start;
  }

  .hour[aria-pressed='true'] {
    border-color: var(--color-accent-text);
  }

  .player {
    display: flex;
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

  .track {
    position: relative;
    flex: 1;
    min-width: 0;
    height: 44px;
    overflow: hidden;
    border-radius: 0.4rem;
    background: color-mix(in srgb, var(--text) 8%, var(--surface-1));
  }

  .track.small {
    height: 0.6rem;
  }

  .track i {
    position: absolute;
    inset-block: 0;
  }

  .sound {
    background: color-mix(in srgb, var(--color-primary-strong) 45%, var(--surface-1));
  }

  .gap {
    min-width: 3px;
    background: repeating-linear-gradient(45deg, var(--state-soon) 0 4px, var(--surface-1) 4px 8px);
  }

  .extract {
    border-inline: 2px solid var(--text);
    background: color-mix(in srgb, var(--color-accent-text) 35%, transparent);
  }

  .mark {
    border-inline-start: 2px solid var(--text-muted);
  }

  .cursor {
    border-inline-start: 3px solid var(--text);
  }

  .track input {
    position: absolute;
    inset: 0;
    width: 100%;
    height: 100%;
    margin: 0;
    padding: 0;
    opacity: 0;
    cursor: pointer;
  }

  .track:focus-within {
    outline: 2px solid var(--color-accent-text);
    outline-offset: 2px;
  }

  output {
    flex: none;
    font-variant-numeric: tabular-nums;
  }

  .landmarks {
    display: grid;
    gap: 0.25rem;
    padding: 0;
    list-style: none;
  }
</style>
