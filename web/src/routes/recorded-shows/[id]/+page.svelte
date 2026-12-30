<script lang="ts">
  import { goto, invalidateAll } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import { untrack } from 'svelte';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import FilePicker from '#lib/components/FilePicker.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import RecordedPartCard from '#lib/components/RecordedPartCard.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { isTrouble } from '#lib/prepared-shows.ts';
  import {
    addParts,
    chooseVersion,
    deleteRecording,
    formatTime,
    moved,
    orderParts,
    removePart,
    renameRecording,
    saveTracks,
    screenPlace,
    sendPart,
    setAdBreak,
    type RecordedTrack
  } from '#lib/recordings.ts';
  import { shortDate } from '#lib/schedule.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();

  const show = $derived(data.recording);
  const gone = $derived(show.problems.includes('slot_gone'));
  const editable = $derived(show.canWrite && !show.frozen && !gone);
  let title = $state(untrack(() => data.recording.title));
  let sending = $state('');

  // Tant qu'un fichier est en vérification, la page se relit seule.
  $effect(() => {
    if (!show.parts.some((part) => part.status === 'processing')) return;
    const timer = setInterval(() => void invalidateAll(), 3000);
    return () => clearInterval(timer);
  });

  const progress = (name: string, ratio: number) =>
    (sending = t('recorded.sending')
      .replace('{name}', () => name)
      .replace('{percent}', () => String(Math.floor(ratio * 100))));

  // La page est relue même après un échec : un envoi coupé s'affiche avec son avancement.
  const change = (action: () => Promise<unknown>, done = '') =>
    actions.run(async () => {
      try {
        await action();
      } finally {
        sending = '';
        await invalidateAll();
      }
    }, done);

  function picked(input: HTMLInputElement) {
    const files = [...(input.files ?? [])];
    input.value = '';
    if (files.length) void change(() => addParts(show.id, files, progress));
  }

  function tracks(partId: string, rows: RecordedTrack[] | null) {
    if (rows === null) actions.error = t('recorded.tracks_invalid');
    else void change(() => saveTracks(show.id, partId, rows), t('recorded.tracks_saved'));
  }

  const remove = () =>
    actions.run(async () => {
      await deleteRecording(show.id);
      await goto(resolve('/recorded-shows'), { invalidateAll: true });
    });

  const slotMs = $derived(Date.parse(show.end) - Date.parse(show.start));
  const limit = $derived(
    t('recorded.frozen_at').replace(
      '{date}',
      () => `${shortDate(show.frozenAt.slice(0, 10))}, ${show.frozenAt.slice(11, 16)}`
    )
  );
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, show.title)}</title>
</svelte:head>

<main>
  <PageHeader
    title={show.title}
    subtitle="{show.show} · {shortDate(show.start.slice(0, 10))} · {show.start.slice(
      11,
      16
    )} – {show.end.slice(11, 16)}"
  />
  <Messages {actions} />
  {#if !gone}
    <Notice kind={isTrouble(show.state) ? 'warning' : 'success'}>
      {t(`recorded.state_${show.state}`)}
    </Notice>
  {/if}

  <section class="card summary">
    {#if show.status === 'ready'}
      <span class="badge ok">{t('recorded.status_ready')}</span>
    {:else}
      <span class="badge wait">{t(`recorded.status_${show.status}`)}</span>
    {/if}
    {#if show.fromStudio}
      <span class="badge">{t('recorded.from_studio')}</span>
      {#if editable}
        <span class="muted">{t('recorded.from_studio_help')}</span>
      {/if}
    {/if}
    {#each show.problems as problem (problem)}
      <Notice kind="warning">
        {t(
          problem === 'screen_unplaced' ? 'recorded.screen_unplaced_problem' : `recorded.${problem}`
        )}
      </Notice>
    {/each}
    <span>{show.frozen ? t('recorded.frozen') : limit}</span>
    <span>
      {t('recorded.total')
        .replace('{parts}', () => formatTime(show.partsMs))
        .replace('{slot}', () => formatTime(slotMs))}
    </span>
    <span class="muted">
      {t('recorded.breaks').replace('{count}', () =>
        String(show.parts.filter((part) => part.adBreakAfter).length)
      )}
    </span>
    {#if editable}
      <form
        class="row"
        onsubmit={(event) => {
          event.preventDefault();
          void change(() => renameRecording(show.id, title), t('recorded.renamed'));
        }}
      >
        <label>
          {t('recorded.title')}
          <input bind:value={title} required maxlength="200" />
        </label>
        <button type="submit" class="secondary" disabled={actions.busy}>
          {t('recorded.rename')}
        </button>
      </form>
    {/if}
  </section>

  <section class="card">
    <h2>{t('recorded.screens')}</h2>
    <p class="muted">{t('recorded.screens_help')}</p>
    {#if show.screens.length}
      <ul class="list-plain screens">
        {#each show.screens as screen (screen.planItemId)}
          <li>
            <strong>{screen.at.slice(11, 16)}</strong>
            {t(`recorded.screen_${screen.kind}`)} · {formatTime(screen.durationMs)}
            <span class={{ badge: true, wait: screen.unplaced }}>{screenPlace(screen)}</span>
            {#if screen.airStatus}
              <span
                class={{
                  badge: true,
                  ok: screen.airStatus === 'aired',
                  wait: screen.airStatus !== 'aired'
                }}
              >
                {t(`recorded.air_${screen.airStatus}`)}
              </span>
            {/if}
          </li>
        {/each}
      </ul>
    {:else}
      <p>{t('recorded.no_screens')}</p>
    {/if}
  </section>

  <h2>{t('recorded.parts')}</h2>
  {#if sending}
    <p class="muted" role="status">{sending}</p>
  {/if}
  <ol class="list-plain">
    {#each show.parts as part (part.id)}
      <RecordedPartCard
        recordingId={show.id}
        {part}
        last={part.position === show.parts.length - 1}
        {editable}
        busy={actions.busy}
        onfile={(file) =>
          void change(() =>
            sendPart(part.id, file, { progress: (ratio) => progress(file.name, ratio) })
          )}
        onbreak={(after) => void change(() => setAdBreak(show.id, part.id, after))}
        onmove={(step) =>
          void change(() =>
            orderParts(
              show.id,
              moved(
                show.parts.map((p) => p.id),
                part.id,
                step
              )
            )
          )}
        onremove={() => void change(() => removePart(show.id, part.id))}
        onchoose={(versionId) => void change(() => chooseVersion(show.id, part.id, versionId))}
        ontracks={(rows) => tracks(part.id, rows)}
      />
    {/each}
  </ol>

  {#if editable}
    <FilePicker
      label={t('recorded.add_parts')}
      hint={t('recorded.add_hint')}
      accept="audio/*"
      multiple
      silent
      disabled={actions.busy}
      onchange={picked}
    />
  {/if}
  {#if show.canWrite && !show.frozen}
    <ConfirmButton
      label={t('recorded.delete')}
      warning={t('recorded.delete_warning')}
      disabled={actions.busy}
      onconfirm={() => void remove()}
    />
  {/if}
</main>

<style>
  .screens li {
    padding: 0.35rem 0;
  }

  .summary {
    display: flex;
    flex-direction: column;
    align-items: flex-start;
    gap: 0.5rem;
  }
</style>
