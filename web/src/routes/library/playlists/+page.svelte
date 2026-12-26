<script lang="ts">
  import { invalidateAll } from '$app/navigation';
  import { page } from '$app/state';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import MusicTabs from '#lib/components/MusicTabs.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import PlaylistCard from '#lib/components/PlaylistCard.svelte';
  import { t } from '#lib/i18n/index.ts';
  import {
    attachPlaylist,
    createPlaylist,
    maxWeight,
    minWeight,
    previewFeed,
    saveFeed,
    savePlaylist,
    settingsOf,
    type FeedPreview,
    type Playlist,
    type Settings
  } from '#lib/playlists.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();
  let name = $state('');
  let weight = $state(3);
  let previewed = $state.raw<{ id: string; preview: FeedPreview }>();

  const change = (action: () => Promise<void>, done = t('playlists.saved')) =>
    actions.run(async () => {
      try {
        await action();
      } finally {
        // Un refus peut venir d'un changement fait dans AzuraCast : on relit dans tous les cas.
        previewed = undefined;
        await invalidateAll();
      }
    }, done);

  const create = () =>
    change(async () => {
      await createPlaylist(name, weight);
      name = '';
    });

  const save = (playlist: Playlist, settings: Settings) =>
    change(() => savePlaylist(playlist.id, settings, settingsOf(playlist)));

  const preview = (id: string, categoryId: string) =>
    actions.run(async () => {
      previewed = { id, preview: await previewFeed(id, categoryId) };
    });
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('playlists.heading'))}</title>
</svelte:head>

<main>
  <PageHeader title={t('playlists.heading')} subtitle={t('playlists.subtitle')} />
  <MusicTabs />
  <Messages {actions} />

  {#if data.playlists.canWrite}
    <form
      class="card row"
      onsubmit={(event) => {
        event.preventDefault();
        void create();
      }}
    >
      <label>{t('playlists.name')} <input required maxlength="200" bind:value={name} /></label>
      <label>
        {t('playlists.weight')}
        <input type="number" required min={minWeight} max={maxWeight} bind:value={weight} />
      </label>
      <button disabled={actions.busy}>{t('playlists.create')}</button>
    </form>
  {/if}

  {#if data.playlists.items.length === 0}
    <Empty text={t('playlists.empty')} />
  {:else}
    <div class="grid">
      {#each data.playlists.items as playlist (playlist.id)}
        <PlaylistCard
          {playlist}
          categories={data.categories}
          canWrite={data.playlists.canWrite}
          busy={actions.busy}
          preview={previewed?.id === playlist.id ? previewed.preview : undefined}
          onsave={(settings) => save(playlist, settings)}
          onattach={(attached) => change(() => attachPlaylist(playlist.id, attached))}
          onpreview={(categoryId) => preview(playlist.id, categoryId)}
          onfeed={(categoryId) => change(() => saveFeed(playlist.id, categoryId))}
        />
      {/each}
    </div>
  {/if}
</main>
