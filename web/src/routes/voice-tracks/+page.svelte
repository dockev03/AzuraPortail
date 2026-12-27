<script lang="ts">
  import { invalidateAll } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import {
    cancelVoiceTrack,
    checkVoiceTrack,
    scheduleVoiceTrack,
    type VoiceMix,
    type Weekday
  } from '#lib/api.ts';
  import ChainEditor from '#lib/components/ChainEditor.svelte';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import SoundPlayer from '#lib/components/SoundPlayer.svelte';
  import TrackPicker from '#lib/components/TrackPicker.svelte';
  import { preciseTime } from '#lib/edits.ts';
  import { t, type MessageKey } from '#lib/i18n/index.ts';
  import { WEEK } from '#lib/schedule.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';
  import {
    blocker,
    placementOf,
    songOf,
    stateOf,
    warningsOf,
    type Song
  } from '#lib/voice-tracks.ts';

  let { data } = $props();
  const actions = new Actions();
  let soundId = $state('');
  let date = $state('');
  let time = $state('');
  let validTo = $state('');
  let repeat = $state(false);
  let days = $state<Weekday[]>([]);
  let chain = $state(false);
  let songs = $state<{ previous: Song | null; next: Song | null }>({ previous: null, next: null });
  let mix = $state.raw<VoiceMix | null>();
  let picking = $state<'previous' | 'next' | null>(null);
  let confirmation = $state<{ of: string; warnings: MessageKey[] }>({ of: '', warnings: [] });
  const selected = $derived(data.sounds.find((sound) => sound.id === soundId));
  const version = $derived(selected?.versions.find((item) => item.id === selected?.versionId));
  const form = $derived({ soundId, date, time, validTo, repeat, days, chain, ...songs, mix });
  const selection = $derived(placementOf(form));
  const missing = $derived(blocker(form));
  const fingerprint = $derived(JSON.stringify(selection));
  const toConfirm = $derived(confirmation.of === fingerprint);
  const dayLabel = (day: Weekday) => t(`schedule.${day}`);

  async function submit() {
    const placement = $state.snapshot(selection);
    const confirmed = toConfirm;
    let saved = false;
    await actions.run(async () => {
      if (!confirmed) {
        const warnings = warningsOf(await checkVoiceTrack(placement));
        if (warnings.length) {
          confirmation = { of: JSON.stringify(placement), warnings };
          return;
        }
      }
      await scheduleVoiceTrack(placement);
      confirmation = { of: '', warnings: [] };
      soundId = '';
      songs = { previous: null, next: null };
      await invalidateAll();
      saved = true;
    });
    if (saved) actions.status = t('voice_track.saved');
  }

  const cancel = (id: string) =>
    actions.run(async () => {
      await cancelVoiceTrack(id);
      await invalidateAll();
    }, t('voice_track.cancelled'));
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('voice_track.heading'))}</title>
</svelte:head>

<main>
  <PageHeader title={t('voice_track.heading')}>
    <a class="button secondary" href={resolve('/sounds')}>{t('voice_track.upload')}</a>
  </PageHeader>
  <Messages {actions} />

  {#if data.sounds.length}
    {#if data.canChain}
      <section class="card flow">
        <label class="row">
          <input type="checkbox" bind:checked={chain} />
          {t('voice_track.chain')}
        </label>
        {#if chain}
          <p class="muted">{t('voice_track.chain_hint')}</p>
          {#each ['previous', 'next'] as const as side (side)}
            <div class="row">
              <span>
                {t(`voice_track.${side}`)} :
                <strong>{songs[side]?.label ?? t('voice_track.song_none')}</strong>
              </span>
              {#if picking !== side}
                <button type="button" class="ghost" onclick={() => (picking = side)}>
                  {t(songs[side] ? 'voice_track.song_change' : 'voice_track.song_choose')}
                </button>
              {/if}
            </div>
            {#if picking === side}
              <TrackPicker
                {actions}
                onpick={(_, track) => {
                  songs[side] = songOf(track);
                  picking = null;
                }}
                oncancel={() => (picking = null)}
              />
            {/if}
          {/each}
        {/if}
      </section>
    {/if}
    <form
      class="card flow"
      onsubmit={(event) => {
        event.preventDefault();
        void submit();
      }}
    >
      <label>
        {t('voice_track.sound')}
        <select required bind:value={soundId}>
          <option value="">{t('voice_track.choose')}</option>
          {#each data.sounds as sound (sound.id)}
            <option value={sound.id}>{sound.title}</option>
          {/each}
        </select>
      </label>
      {#if selected && version}
        {#key version.id}
          <SoundPlayer sound={selected} {version} />
        {/key}
      {/if}
      {#if chain && version && songs.previous && songs.next && songs.previous.id !== songs.next.id}
        {#key `${version.id} ${songs.previous.id} ${songs.next.id}`}
          <ChainEditor {soundId} {version} previous={songs.previous} next={songs.next} bind:mix />
        {/key}
      {/if}
      <div class="row">
        <label>{t('voice_track.date')} <input type="date" required bind:value={date} /></label>
        <label>{t('voice_track.time')} <input type="time" required bind:value={time} /></label>
      </div>
      {#if !chain}
        <label class="row">
          <input type="checkbox" bind:checked={repeat} />
          {t('voice_track.repeat')}
        </label>
      {/if}
      {#if repeat && !chain}
        <fieldset>
          <legend>{t('voice_track.days')}</legend>
          <div class="row">
            {#each WEEK as day (day)}
              <label class="row">
                <input type="checkbox" value={day} bind:group={days} />
                {dayLabel(day)}
              </label>
            {/each}
          </div>
        </fieldset>
        <label>
          {t('voice_track.valid_to')} <input type="date" required min={date} bind:value={validTo} />
        </label>
      {/if}
      {#if toConfirm}
        {#each confirmation.warnings as warning (warning)}
          <p role="status">{t(warning)}</p>
        {/each}
      {/if}
      {#if missing}
        <p class="muted">{t(missing)}</p>
      {/if}
      <button type="submit" disabled={actions.busy || missing !== null}>
        {t(toConfirm ? 'voice_track.confirm' : 'voice_track.schedule')}
      </button>
    </form>
  {:else}
    <Empty text={t('voice_track.no_sound')} />
  {/if}

  <h2>{t('voice_track.list')}</h2>
  {#if data.items.length}
    <ul class="list-plain">
      {#each data.items as item (item.id)}
        {const state = $derived(stateOf(item))}
        <li class="card flow">
          <strong>{item.title}</strong>
          <span>
            {new Intl.DateTimeFormat('fr', { dateStyle: 'medium', timeZone: 'UTC' }).format(
              new Date(item.date)
            )}
            · {item.time.slice(0, 5)}
            {#if item.days.length}
              · {item.days.map(dayLabel).join(', ')}
              · {t('voice_track.valid_to')}
              {new Intl.DateTimeFormat('fr', { dateStyle: 'medium', timeZone: 'UTC' }).format(
                new Date(item.validTo)
              )}
            {/if}
          </span>
          {#if item.previousSong && item.nextSong}
            <span>
              {t('voice_track.sequence')
                .replace('{previous}', () => item.previousSong ?? '')
                .replace('{next}', () => item.nextSong ?? '')}
            </span>
          {/if}
          {#if item.mix}
            <span class="muted">
              {t('voice_mix.summary')
                .replace('{lead}', () => preciseTime(item.mix?.voiceLeadMs ?? 0))
                .replace('{duck}', () => String(item.mix?.musicDuckDb))}
            </span>
          {/if}
          {#if state}
            <span>{t(state)}</span>
          {/if}
          {#if item.canCancel}
            <ConfirmButton
              label={t('voice_track.cancel')}
              warning={t('voice_track.cancel_confirm')}
              disabled={actions.busy}
              onconfirm={() => void cancel(item.id)}
            />
          {/if}
        </li>
      {/each}
    </ul>
  {:else}
    <Empty text={t('voice_track.empty')} />
  {/if}
</main>
