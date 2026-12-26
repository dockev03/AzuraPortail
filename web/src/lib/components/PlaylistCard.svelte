<script lang="ts">
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import { stationTime } from '#lib/date.ts';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import {
    canBeFed,
    maxWeight,
    minWeight,
    percent,
    settingsOf,
    type FeedPreview,
    type Playlist,
    type Settings
  } from '#lib/playlists.ts';

  interface Props {
    playlist: Playlist;
    categories: { id: string; name: string }[];
    canWrite: boolean;
    busy: boolean;
    preview?: FeedPreview;
    onsave: (settings: Settings) => void;
    onattach: (attached: boolean) => void;
    onpreview: (categoryId: string) => void;
    onfeed: (categoryId: string | null) => void;
  }

  let {
    playlist,
    categories,
    canWrite,
    busy,
    preview,
    onsave,
    onattach,
    onpreview,
    onfeed
  }: Props = $props();

  const editable = $derived(canWrite && playlist.attached);
  // Repart des valeurs du serveur à chaque rechargement.
  let draft = $derived.by(() => {
    const values = $state(settingsOf(playlist));
    return values;
  });
  let category = $derived(playlist.categoryId ?? '');
  const categoryName = $derived(categories.find((c) => c.id === playlist.categoryId)?.name);
</script>

<article class="card">
  <h2>{playlist.name}</h2>
  <p class="row">
    <span class={['badge', { ok: playlist.enabled }]}>
      {t(playlist.enabled ? 'playlists.enabled' : 'playlists.disabled')}
    </span>
    <span class="badge">
      {t(playlist.attached ? 'playlists.attached' : 'playlists.not_attached')}
    </span>
    {#if playlist.jingle}<span class="badge wait">{t('playlists.jingle')}</span>{/if}
    {#if playlist.scheduled}<span class="badge wait">{t('playlists.scheduled')}</span>{/if}
    {#if !playlist.forecast}<span class="badge wait">{t('playlists.special')}</span>{/if}
  </p>
  <p class="muted">
    {t('playlists.tracks').replace('{count}', () => String(playlist.tracks))}
    {#if playlist.folderTracks > 0}
      · {t('playlists.folder_tracks').replace('{count}', () => String(playlist.folderTracks))}
    {/if}
    · {t('playlists.weight_value').replace('{weight}', () => String(playlist.weight))}
    {#if playlist.share !== null}
      · {t('playlists.share').replace('{share}', () => percent(playlist.share))}
    {/if}
  </p>
  {#if categoryName}
    <p>{t('playlists.fed_by').replace('{category}', () => categoryName)}</p>
    {#if playlist.fedAt}
      <p class="muted">
        {t('playlists.fed_at').replace('{date}', () => stationTime(playlist.fedAt!))}
      </p>
    {/if}
  {/if}
  {#if playlist.feedError}
    <p class="notice warning" role="status">{errorMessage(playlist.feedError)}</p>
  {/if}

  {#if editable}
    <form
      class="row"
      onsubmit={(event) => {
        event.preventDefault();
        onsave($state.snapshot(draft));
      }}
    >
      <label>
        {t('playlists.name')} <input required maxlength="200" bind:value={draft.name} />
      </label>
      <label>
        {t('playlists.weight')}
        <input type="number" required min={minWeight} max={maxWeight} bind:value={draft.weight} />
      </label>
      <label><input type="checkbox" bind:checked={draft.enabled} /> {t('playlists.on_air')}</label>
      <button disabled={busy}>{t('common.save')}</button>
    </form>
  {/if}

  {#if editable && canBeFed(playlist)}
    <div class="row">
      <label>
        {t('playlists.feed')}
        <select
          bind:value={category}
          onchange={() => {
            if (category && category !== playlist.categoryId) onpreview(category);
          }}
        >
          <option value="">{t('playlists.feed_none')}</option>
          {#each categories as item (item.id)}
            <option value={item.id}>{item.name}</option>
          {/each}
        </select>
      </label>
      {#if category !== (playlist.categoryId ?? '')}
        {#if !category}
          <button type="button" disabled={busy} onclick={() => onfeed(null)}>
            {t('playlists.feed_stop')}
          </button>
        {:else if preview}
          <span role="status">
            {t('playlists.preview')
              .replace('{added}', () => String(preview.added))
              .replace('{removed}', () => String(preview.removed))}
            {#if preview.keptByFolder > 0}
              {t('playlists.preview_folder').replace('{count}', () => String(preview.keptByFolder))}
            {/if}
            {#if preview.categoryTracks === 0}
              {t('playlists.preview_empty')}
            {/if}
          </span>
          <button type="button" disabled={busy} onclick={() => onfeed(category)}>
            {t('playlists.feed_confirm')}
          </button>
        {/if}
      {/if}
    </div>
  {/if}

  {#if canWrite}
    {#if playlist.attached}
      <ConfirmButton
        label={t('playlists.detach')}
        warning={t('playlists.detach_warning')}
        disabled={busy}
        onconfirm={() => onattach(false)}
      />
    {:else}
      <ConfirmButton
        label={t('playlists.attach')}
        warning={t('playlists.attach_warning')}
        disabled={busy}
        onconfirm={() => onattach(true)}
      />
    {/if}
  {/if}
</article>
