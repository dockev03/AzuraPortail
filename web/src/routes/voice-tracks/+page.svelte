<script lang="ts">
  import { invalidateAll } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import {
    cancelVoiceTrack,
    checkVoiceTrack,
    scheduleVoiceTrack,
    type VoiceTrackPlacement,
    type Weekday
  } from '#lib/api.ts';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import SoundPlayer from '#lib/components/SoundPlayer.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { WEEK } from '#lib/schedule.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();
  let soundId = $state('');
  let date = $state('');
  let time = $state('');
  let validTo = $state('');
  let repeat = $state(false);
  let days = $state<Weekday[]>([]);
  let liveConfirmation = $state('');
  const selected = $derived(data.sounds.find((sound) => sound.id === soundId));
  const version = $derived(selected?.versions.find((item) => item.id === selected?.versionId));
  const selection = $derived<VoiceTrackPlacement>({
    soundId,
    date,
    time: time ? `${time}:00` : '',
    validTo: repeat ? validTo : date,
    days: repeat ? days : []
  });
  const fingerprint = $derived(JSON.stringify(selection));
  const dayLabel = (day: Weekday) => t(`schedule.${day}`);

  async function submit() {
    const placement = $state.snapshot(selection);
    const confirmed = liveConfirmation === fingerprint;
    let saved = false;
    await actions.run(async () => {
      if (!confirmed && (await checkVoiceTrack(placement)).scheduledLive) {
        liveConfirmation = JSON.stringify(placement);
        return;
      }
      await scheduleVoiceTrack(placement);
      liveConfirmation = '';
      soundId = '';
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
      <div class="row">
        <label>{t('voice_track.date')} <input type="date" required bind:value={date} /></label>
        <label>{t('voice_track.time')} <input type="time" required bind:value={time} /></label>
      </div>
      <label class="row">
        <input type="checkbox" bind:checked={repeat} />
        {t('voice_track.repeat')}
      </label>
      {#if repeat}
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
      {#if liveConfirmation === fingerprint}
        <p role="status">{t('voice_track.live_warning')}</p>
      {/if}
      <button type="submit" disabled={actions.busy || !soundId || (repeat && !days.length)}>
        {t(liveConfirmation === fingerprint ? 'voice_track.confirm' : 'voice_track.schedule')}
      </button>
    </form>
  {:else}
    <Empty text={t('voice_track.no_sound')} />
  {/if}

  <h2>{t('voice_track.list')}</h2>
  {#if data.items.length}
    <ul class="list-plain">
      {#each data.items as item (item.id)}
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
          {#if item.cancelledAt}
            <span>{t('voice_track.cancelled')}</span>
          {:else}
            {#if item.lastOutcome === 'aired' || item.lastOutcome === 'partial' || item.lastOutcome === 'missed'}
              <span>{t(`segments.state_${item.lastOutcome}`)}</span>
            {/if}
            {#if item.canCancel}
              <ConfirmButton
                label={t('voice_track.cancel')}
                warning={t('voice_track.cancel_confirm')}
                disabled={actions.busy}
                onconfirm={() => void cancel(item.id)}
              />
            {/if}
          {/if}
        </li>
      {/each}
    </ul>
  {:else}
    <Empty text={t('voice_track.empty')} />
  {/if}
</main>
