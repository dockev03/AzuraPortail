<script lang="ts">
  import RefreshCw from '@lucide/svelte/icons/refresh-cw';
  import { goto, invalidateAll } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import CueEditor from '#lib/components/CueEditor.svelte';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import MusicTabs from '#lib/components/MusicTabs.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import ForbiddenWindows from '#lib/components/ForbiddenWindows.svelte';
  import TrackForm from '#lib/components/TrackForm.svelte';
  import { stationTime } from '#lib/date.ts';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import {
    addCategory,
    bulkTracks,
    deleteCategory,
    emptyBulk,
    languageName,
    languages,
    none,
    query,
    saveTrack,
    setCategoryQuota,
    syncLibrary,
    trackDetail,
    unknownLanguage,
    type Filters,
    type TrackDetail,
    type TrackSheet
  } from '#lib/library.ts';
  import { cueSheet, saveCues, type CuePoints, type CueSheet } from '#lib/cues.ts';
  import { forbidden, saveForbidden, type ForbiddenWindow } from '#lib/clocks.ts';
  import { formatDuration } from '#lib/rundown.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();
  const library = $derived(data.library);
  const filters = $derived(data.filters);
  const pages = $derived(Math.max(1, Math.ceil(library.total / library.pageSize)));
  const statuses = ['active', 'duplicates', 'retired'] as const;

  // La sélection ne survit pas à un changement de liste : on ne modifie que ce qu'on voit.
  let selected = $derived.by<string[]>(() => {
    void data.library;
    const ids = $state<string[]>([]);
    return ids;
  });
  let detail = $state.raw<TrackDetail>();
  /** Heure de la fiche lue. Écrire les points la change sans toucher à la saisie en cours. */
  let seenAt = $state('');
  let cues = $state.raw<CueSheet>();
  let windows = $state.raw<ForbiddenWindow[]>([]);
  let bulk = $state(emptyBulk());
  let failures = $state.raw<{ id: string; label: string; code: string }[]>([]);
  let newCategory = $state('');

  const show = (changed: Partial<Filters>) => {
    const search = query({ ...filters, page: 1, ...changed }).slice(1);
    return goto(resolve(`/library?${search}`), { reset: false });
  };

  const open = (id: string) =>
    actions.run(async () => {
      [detail, windows] = await Promise.all([trackDetail(id), forbidden(id)]);
      seenAt = detail.track.updatedAt;
      cues = undefined;
    });

  const forbid = (next: ForbiddenWindow[]) =>
    actions.run(async () => {
      await saveForbidden(detail!.track.id, next);
      windows = next;
    }, t('clocks.saved'));

  const save = (sheet: TrackSheet) =>
    actions.run(async () => {
      await saveTrack(detail!.track.id, sheet, seenAt);
      detail = cues = undefined;
      await invalidateAll();
    }, t('library.saved'));

  const openCues = () =>
    actions.run(async () => {
      cues = await cueSheet(detail!.track.id);
    });

  const saveTrackCues = (points: CuePoints, seen: CuePoints) =>
    actions.run(async () => {
      const { id } = detail!.track;
      await saveCues(id, points, seen);
      const [fresh, sheet] = await Promise.all([trackDetail(id), cueSheet(id)]);
      cues = sheet;
      seenAt = fresh.track.updatedAt;
      // Un autre a modifié la fiche entre-temps : la montrer, plutôt que de l'écraser au prochain envoi.
      const same = { ...fresh.track, updatedAt: detail!.track.updatedAt };
      if (JSON.stringify(same) !== JSON.stringify(detail!.track)) detail = fresh;
    }, t('cues.saved'));

  const apply = async () => {
    let done = '';
    failures = [];
    await actions.run(async () => {
      const result = await bulkTracks(selected, bulk);
      failures = result.failures;
      await invalidateAll();
      bulk = emptyBulk();
      done = t('library.bulk_done').replace('{count}', () => String(result.updated));
    });
    // Posé après coup : « run » efface le message pendant l’action.
    if (done) actions.status = done;
  };

  const sync = () => actions.run(syncLibrary, t('library.sync_requested'));

  const createCategory = () =>
    actions.run(async () => {
      await addCategory(newCategory);
      newCategory = '';
      await invalidateAll();
    });

  const markDressing = (id: string, excluded: boolean) =>
    actions.run(async () => {
      await setCategoryQuota(id, excluded);
      await invalidateAll();
    });

  const removeCategory = (id: string) =>
    actions.run(async () => {
      await deleteCategory(id);
      await invalidateAll();
    });
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('library.heading'))}</title>
</svelte:head>

<main>
  <PageHeader
    title={t('library.heading')}
    subtitle={t('library.summary')
      .replace('{active}', () => String(library.counts.active))
      .replace('{unknown}', () => String(library.counts.unknownLanguage))
      .replace('{duplicates}', () => String(library.counts.duplicates))}
  >
    {#if library.canWrite}
      <button type="button" onclick={sync} disabled={actions.busy}>
        <RefreshCw size={18} strokeWidth={1.5} aria-hidden="true" />
        {t('library.sync')}
      </button>
    {/if}
  </PageHeader>
  <MusicTabs />

  <p class="muted">
    {library.sync.lastSuccessAt
      ? t('library.last_sync').replace('{date}', () => stationTime(library.sync.lastSuccessAt!))
      : t('library.never_synced')}
  </p>
  {#if library.sync.error}
    <p class="notice warning" role="status">
      {t('library.sync_failed')}
      {errorMessage(library.sync.error)}
    </p>
  {/if}

  <Messages {actions} />
  {#if failures.length > 0}
    <div class="notice error" role="alert">
      <div>
        <p>{t('library.bulk_failed').replace('{count}', () => String(failures.length))}</p>
        <ul>
          {#each failures as failure (failure.id)}
            <li>{failure.label} : {errorMessage(failure.code)}</li>
          {/each}
        </ul>
      </div>
    </div>
  {/if}

  <form
    class="card row"
    onsubmit={(event) => {
      event.preventDefault();
      void show({ q: String(new FormData(event.currentTarget).get('q') ?? '') });
    }}
  >
    <span class="row filters" role="group" aria-label={t('library.filter_status')}>
      {#each statuses as status (status)}
        <button
          type="button"
          aria-pressed={filters.status === status}
          onclick={() => show({ status })}
        >
          {t(`library.status_${status}`)}
          {status === 'active'
            ? library.counts.active
            : status === 'duplicates'
              ? library.counts.duplicates
              : library.counts.retired}
        </button>
      {/each}
    </span>
    <input
      type="search"
      name="q"
      value={filters.q}
      placeholder={t('library.search')}
      aria-label={t('library.search')}
    />
    <select
      aria-label={t('library.category')}
      value={filters.category}
      onchange={(event) => show({ category: event.currentTarget.value })}
    >
      <option value="">{t('library.all_categories')}</option>
      <option value={none}>{t('library.no_category')}</option>
      {#each data.categories as category (category.id)}
        <option value={category.id}>{category.name}</option>
      {/each}
    </select>
    <select
      aria-label={t('library.language')}
      value={filters.language}
      onchange={(event) => show({ language: event.currentTarget.value })}
    >
      <option value="">{t('library.all_languages')}</option>
      <option value={unknownLanguage}>{t('library.unknown_language')}</option>
      {#each library.languages as code (code)}
        <option value={code}>{languageName(code)}</option>
      {/each}
    </select>
    <select
      aria-label={t('library.tag')}
      value={filters.tag}
      onchange={(event) => show({ tag: event.currentTarget.value })}
    >
      <option value="">{t('library.all_tags')}</option>
      {#each library.tags as tag (tag)}
        <option value={tag}>{tag}</option>
      {/each}
    </select>
  </form>

  {#if detail}
    <TrackForm
      {detail}
      categories={data.categories}
      canWrite={library.canWrite}
      busy={actions.busy}
      onsave={save}
      oncues={openCues}
      onclose={() => (detail = cues = undefined)}
    />
    {#if cues}
      <!-- Refait à chaque lecture : l'historique repart des points enregistrés. -->
      {#key cues}
        <CueEditor
          id={detail.track.id}
          title={detail.track.title}
          initial={cues}
          canWrite={library.canWrite}
          busy={actions.busy}
          onsave={saveTrackCues}
          onclose={() => (cues = undefined)}
        />
      {/key}
    {/if}
    <ForbiddenWindows {windows} canWrite={library.canWrite} busy={actions.busy} onsave={forbid} />
  {/if}

  {#if library.canWrite && selected.length > 0}
    <form
      class="card"
      onsubmit={(event) => {
        event.preventDefault();
        void apply();
      }}
    >
      <h2>{t('library.bulk').replace('{count}', () => String(selected.length))}</h2>
      <p class="muted">{t('library.bulk_help')}</p>
      <div class="row">
        <label>
          {t('library.category')}
          <select bind:value={bulk.category}>
            <option value="">{t('library.unchanged')}</option>
            <option value={none}>{t('library.no_category')}</option>
            {#each data.categories as category (category.id)}
              <option value={category.id}>{category.name}</option>
            {/each}
          </select>
        </label>
        <label>
          {t('library.language')}
          <select bind:value={bulk.language}>
            <option value="">{t('library.unchanged')}</option>
            <option value={unknownLanguage}>{t('library.unknown_language')}</option>
            {#each languages as code (code)}
              <option value={code}>{languageName(code)}</option>
            {/each}
          </select>
        </label>
        <label>
          {t('library.bpm')} <input type="number" min="30" max="300" bind:value={bulk.bpm} />
        </label>
        <label>
          {t('library.energy')} <input type="number" min="1" max="5" bind:value={bulk.energy} />
        </label>
        <label>{t('library.add_tags')} <input bind:value={bulk.addTags} /></label>
        <label>{t('library.remove_tags')} <input bind:value={bulk.removeTags} /></label>
        <label>{t('library.label')} <input maxlength="200" bind:value={bulk.label} /></label>
        <label>{t('library.composer')} <input maxlength="200" bind:value={bulk.composer} /></label>
        <label>{t('library.artist')} <input maxlength="255" bind:value={bulk.artist} /></label>
        <label>{t('library.album')} <input maxlength="200" bind:value={bulk.album} /></label>
        <label>{t('library.genre')} <input maxlength="255" bind:value={bulk.genre} /></label>
      </div>
      <button disabled={actions.busy}>{t('library.apply')}</button>
    </form>
  {/if}

  {#if library.items.length === 0}
    <Empty text={t('library.empty')} />
  {:else}
    <div class="card scroll">
      <table>
        <thead>
          <tr>
            {#if library.canWrite}
              <th>
                <input
                  type="checkbox"
                  aria-label={t('library.select_all')}
                  checked={selected.length === library.items.length}
                  onchange={(event) =>
                    (selected = event.currentTarget.checked
                      ? library.items.map((track) => track.id)
                      : [])}
                />
              </th>
            {/if}
            <th>{t('library.title')}</th>
            <th>{t('library.artist')}</th>
            <th>{t('library.category')}</th>
            <th>{t('library.language')}</th>
            <th>{t('library.bpm')}</th>
            <th>{t('library.duration')}</th>
          </tr>
        </thead>
        <tbody>
          {#each library.items as track (track.id)}
            <tr>
              {#if library.canWrite}
                <td>
                  <input
                    type="checkbox"
                    value={track.id}
                    bind:group={selected}
                    aria-label={t('library.select').replace('{title}', () => track.title)}
                  />
                </td>
              {/if}
              <td>
                <button
                  type="button"
                  class="ghost"
                  aria-label={t('library.open').replace('{title}', () => track.title)}
                  onclick={() => open(track.id)}
                >
                  {track.title || track.path}
                </button>
                {#if track.isDuplicate}
                  <span class="badge wait">{t('library.duplicate')}</span>
                {/if}
                {#if track.retiredAt}
                  <span class="badge">{t('library.retired')}</span>
                {/if}
              </td>
              <td>{track.artist}</td>
              <td>{data.categories.find((c) => c.id === track.categoryId)?.name ?? ''}</td>
              <td>
                {track.language ? languageName(track.language) : t('library.unknown_language')}
              </td>
              <td>{track.bpm ?? ''}</td>
              <td>{formatDuration(Math.round(track.lengthMs / 1000))}</td>
            </tr>
          {/each}
        </tbody>
      </table>
    </div>
    {#if pages > 1}
      <nav class="row" aria-label={t('library.heading')}>
        <button
          type="button"
          class="ghost"
          disabled={filters.page <= 1}
          onclick={() => show({ page: filters.page - 1 })}
        >
          {t('library.previous')}
        </button>
        <span>
          {t('library.pages')
            .replace('{page}', () => String(filters.page))
            .replace('{count}', () => String(pages))}
        </span>
        <button
          type="button"
          class="ghost"
          disabled={filters.page >= pages}
          onclick={() => show({ page: filters.page + 1 })}
        >
          {t('library.next')}
        </button>
      </nav>
    {/if}
  {/if}

  {#if library.canWrite}
    <section class="card">
      <h2>{t('library.categories')}</h2>
      <form
        class="row"
        onsubmit={(event) => {
          event.preventDefault();
          void createCategory();
        }}
      >
        <input
          required
          maxlength="60"
          aria-label={t('library.category_name')}
          placeholder={t('library.category_name')}
          bind:value={newCategory}
        />
        <button disabled={actions.busy}>{t('library.category_add')}</button>
      </form>
      <ul class="list-plain">
        {#each data.categories as category (category.id)}
          <li class="row">
            <strong>{category.name}</strong>
            <span class="muted">
              {t('library.category_count').replace('{count}', () => String(category.tracks))}
            </span>
            <label>
              <input
                type="checkbox"
                checked={category.excludedFromQuota}
                disabled={actions.busy}
                onchange={(event) => markDressing(category.id, event.currentTarget.checked)}
              />
              {t('library.category_dressing')}
            </label>
            <ConfirmButton
              label={t('library.category_delete')}
              warning={t('library.category_delete_confirm')}
              disabled={actions.busy}
              onconfirm={() => removeCategory(category.id)}
            />
          </li>
        {/each}
      </ul>
    </section>
  {/if}
</main>
