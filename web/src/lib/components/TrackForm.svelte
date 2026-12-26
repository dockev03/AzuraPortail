<script lang="ts">
  import { stationTime } from '#lib/date.ts';
  import { t } from '#lib/i18n/index.ts';
  import {
    languageName,
    languages,
    splitTags,
    type Category,
    type TrackDetail,
    type TrackSheet
  } from '#lib/library.ts';
  import { formatDuration } from '#lib/rundown.ts';

  interface Props {
    detail: TrackDetail;
    categories: Category[];
    canWrite: boolean;
    busy: boolean;
    onsave: (sheet: TrackSheet) => void;
    /** Ouvre les points de repère. */
    oncues: () => void;
    onclose: () => void;
  }

  let { detail, categories, canWrite, busy, onsave, oncues, onclose }: Props = $props();
  const track = $derived(detail.track);
  // Copie de saisie, refaite à chaque fiche ouverte.
  const form = $derived.by(() => {
    const fields = $state({
      title: track.title,
      artist: track.artist,
      album: track.album,
      genre: track.genre,
      isrc: track.isrc,
      label: track.label ?? '',
      composer: track.composer ?? '',
      language: track.language ?? '',
      bpm: track.bpm,
      energy: track.energy,
      categoryId: track.categoryId ?? '',
      tags: track.tags.join(', ')
    });
    return fields;
  });
  const choices = $derived(
    track.language && !languages.includes(track.language)
      ? [...languages, track.language]
      : languages
  );
  const gone = $derived(track.retiredAt !== null);

  const save = () =>
    onsave({
      ...form,
      label: form.label || null,
      composer: form.composer || null,
      language: form.language || null,
      categoryId: form.categoryId || null,
      tags: splitTags(form.tags)
    });
</script>

<form
  class="card"
  aria-label={track.title}
  onsubmit={(event) => {
    event.preventDefault();
    save();
  }}
>
  <h2>{track.artist ? `${track.artist} - ${track.title}` : track.title}</h2>
  <p class="muted">
    {formatDuration(Math.round(track.lengthMs / 1000))} · {track.path} ·
    {t('library.history').replace('{count}', () => String(detail.plays))}
    {#if detail.lastPlayedAt}
      , {t('library.last_played').replace('{date}', () => stationTime(detail.lastPlayedAt!))}
    {/if}
  </p>

  <fieldset disabled={!canWrite || gone}>
    <legend>{t('library.file_tags')}</legend>
    <div class="row">
      <label>{t('library.title')} <input required maxlength="255" bind:value={form.title} /></label>
      <label>{t('library.artist')} <input maxlength="255" bind:value={form.artist} /></label>
      <label>{t('library.album')} <input maxlength="200" bind:value={form.album} /></label>
      <label>{t('library.genre')} <input maxlength="255" bind:value={form.genre} /></label>
      <label>{t('library.isrc')} <input maxlength="15" bind:value={form.isrc} /></label>
    </div>
  </fieldset>

  <fieldset disabled={!canWrite}>
    <legend>{t('library.portal_fields')}</legend>
    <div class="row">
      <label>
        {t('library.category')}
        <select bind:value={form.categoryId}>
          <option value="">{t('library.no_category')}</option>
          {#each categories as category (category.id)}
            <option value={category.id}>{category.name}</option>
          {/each}
        </select>
      </label>
      <label>
        {t('library.language')}
        <select bind:value={form.language}>
          <option value="">{t('library.unknown_language')}</option>
          {#each choices as code (code)}
            <option value={code}>{languageName(code)}</option>
          {/each}
        </select>
      </label>
      <label>
        {t('library.bpm')} <input type="number" min="30" max="300" bind:value={form.bpm} />
      </label>
      <label>
        {t('library.energy')} <input type="number" min="1" max="5" bind:value={form.energy} />
      </label>
      <label>{t('library.label')} <input maxlength="200" bind:value={form.label} /></label>
      <label>{t('library.composer')} <input maxlength="200" bind:value={form.composer} /></label>
      <label>{t('library.tags')} <input bind:value={form.tags} /></label>
    </div>
  </fieldset>

  {#if detail.duplicates.length > 0}
    <h3>{t('library.duplicates_of')}</h3>
    <ul>
      {#each detail.duplicates as other (other.id)}
        <li>
          {other.artist} - {other.title}
          <span class="muted">
            {formatDuration(Math.round(other.lengthMs / 1000))} · {other.path}
          </span>
        </li>
      {/each}
    </ul>
  {/if}

  <div class="row">
    {#if canWrite}
      <button disabled={busy}>{t('common.save')}</button>
    {/if}
    {#if !gone}
      <button type="button" class="ghost" disabled={busy} onclick={oncues}>
        {t('cues.open')}
      </button>
    {/if}
    <button type="button" class="ghost" onclick={onclose}>{t('common.close')}</button>
  </div>
</form>
