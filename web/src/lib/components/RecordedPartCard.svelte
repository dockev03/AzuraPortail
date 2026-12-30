<script lang="ts">
  import ArrowDown from '@lucide/svelte/icons/arrow-down';
  import ArrowUp from '@lucide/svelte/icons/arrow-up';
  import { untrack } from 'svelte';
  import { decimal } from '#lib/audio.ts';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import FilePicker from '#lib/components/FilePicker.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import SoundPlayer from '#lib/components/SoundPlayer.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { formatTime, parseTime, type RecordedPart, type RecordedTrack } from '#lib/recordings.ts';

  interface Props {
    recordingId: string;
    part: RecordedPart;
    last: boolean;
    editable: boolean;
    busy: boolean;
    onfile: (file: File) => void;
    onbreak: (after: boolean) => void;
    onmove: (step: -1 | 1) => void;
    onremove: () => void;
    onchoose: (versionId: string) => void;
    ontracks: (tracks: RecordedTrack[] | null) => void;
  }

  let {
    recordingId,
    part,
    last,
    editable,
    busy,
    onfile,
    onbreak,
    onmove,
    onremove,
    onchoose,
    ontracks
  }: Props = $props();

  const name = $derived(t('recorded.part').replace('{number}', () => String(part.position + 1)));
  let time = $state(0);
  let heard = $state<string>();
  const version = $derived(
    part.versions.find((v) => v.id === heard) ?? part.versions.find((v) => v.id === part.versionId)
  );

  const rows = () =>
    part.tracks.map((track) => ({
      time: formatTime(track.offsetMs),
      title: track.title,
      artist: track.artist ?? ''
    }));
  // La saisie en cours survit aux rafraîchissements : elle ne repart du serveur que s'il change.
  let tracks = $state(untrack(rows));
  let known = untrack(() => JSON.stringify(part.tracks));
  $effect(() => {
    const next = JSON.stringify(part.tracks);
    if (next !== known) {
      known = next;
      tracks = untrack(rows);
    }
  });

  const interrupted = $derived(
    part.sizeBytes
      ? t('recorded.interrupted')
          .replace('{percent}', () =>
            String(Math.floor((100 * (part.receivedBytes ?? 0)) / part.sizeBytes!))
          )
          .replace('{name}', () => part.fileName ?? '')
      : ''
  );

  function save(event: SubmitEvent) {
    event.preventDefault();
    const parsed = tracks.map((row) => ({
      offsetMs: parseTime(row.time),
      title: row.title.trim(),
      artist: row.artist.trim() || null
    }));
    ontracks(
      parsed.some((row) => row.offsetMs === null || !row.title) ? null : (parsed as RecordedTrack[])
    );
  }

  function picked(input: HTMLInputElement) {
    const file = input.files?.[0];
    input.value = '';
    if (file) onfile(file);
  }
</script>

<li class="card part">
  <div class="row head">
    <h3>{name}</h3>
    <span class="muted">{part.fileName}</span>
    {#if part.durationMs}<span class="muted">{formatTime(part.durationMs)}</span>{/if}
    {#if part.airStatus}
      <span
        class={{ badge: true, ok: part.airStatus === 'aired', wait: part.airStatus !== 'aired' }}
      >
        {t(`recorded.air_${part.airStatus}`)}{part.airStatus === 'partial' && part.playedMs !== null
          ? ` · ${formatTime(part.playedMs)}`
          : ''}
      </span>
    {:else if part.wontAir}
      <span class="badge wait">{t('recorded.wont_air')}</span>
    {:else if part.expectedAt}
      <span class="badge">
        {t('recorded.expected').replace('{time}', () => part.expectedAt!.slice(11, 16))}
      </span>
    {/if}
  </div>

  {#if interrupted}
    <Notice kind="warning">{interrupted}</Notice>
  {/if}
  {#if part.status === 'processing'}
    <span class="badge wait" role="status">{t('recorded.analyzing')}</span>
  {:else if part.status === 'rejected'}
    <Notice kind="error">{t(`sounds.rejected_${part.rejection as 'not_audio'}`)}</Notice>
  {:else if part.status === 'ready' && version}
    {#if part.versions.length > 1}
      <div class="row filters" role="group" aria-label={t('sounds.versions')}>
        {#each part.versions as candidate (candidate.id)}
          <button
            type="button"
            aria-pressed={candidate.id === version.id}
            onclick={() => (heard = candidate.id)}
          >
            {t(candidate.origin === 'correction' ? 'sounds.after' : 'sounds.before')}
          </button>
        {/each}
        {#if version.id === part.versionId}
          <span class="badge ok">{t('sounds.retained')}</span>
        {:else if editable}
          <button type="button" class="ghost" disabled={busy} onclick={() => onchoose(version.id)}>
            {t(version.origin === 'correction' ? 'sounds.use_correction' : 'sounds.use_original')}
          </button>
        {/if}
      </div>
    {/if}
    {#key version.id}
      <SoundPlayer
        sound={{ id: part.id, title: name }}
        {version}
        source="/api/recorded-shows/{recordingId}/parts/{part.id}/preview"
        bind:time
      />
    {/key}
    <small class="muted">
      {t('sounds.measures')
        .replace('{lufs}', () => decimal(version.lufs))
        .replace('{peak}', () => decimal(version.peakDb))
        .replace('{start}', () => decimal((version.leadingSilenceMs ?? 0) / 1000))
        .replace('{end}', () => decimal((version.trailingSilenceMs ?? 0) / 1000))}
    </small>
    {#if part.warnings.length > 0}
      <Notice kind="warning">
        {#each part.warnings as warning (warning)}
          <div>{t(`sounds.warning_${warning as 'silent'}`)}</div>
        {/each}
      </Notice>
    {/if}
  {/if}

  <label class="check">
    <input
      type="checkbox"
      checked={part.adBreakAfter}
      disabled={!editable || busy}
      onchange={(event) => onbreak(event.currentTarget.checked)}
    />
    {t('recorded.ad_break')}
  </label>

  <form onsubmit={save}>
    <fieldset disabled={!editable || busy}>
      <legend>{t('recorded.tracks')}</legend>
      {#each tracks as track, index (track)}
        <div class="track">
          <label>
            {t('recorded.track_time')}
            <input bind:value={track.time} size="7" inputmode="numeric" />
          </label>
          <label>
            {t('recorded.track_title')}
            <input bind:value={track.title} maxlength="200" />
          </label>
          <label>
            {t('recorded.track_artist')}
            <input bind:value={track.artist} maxlength="200" />
          </label>
          {#if editable}
            <button type="button" class="ghost" onclick={() => tracks.splice(index, 1)}>
              {t('recorded.track_remove')}
            </button>
          {/if}
        </div>
      {:else}
        <p class="muted">{t('recorded.no_tracks')}</p>
      {/each}
      {#if editable}
        <div class="row">
          <button
            type="button"
            class="ghost"
            onclick={() => tracks.push({ time: formatTime(time * 1000), title: '', artist: '' })}
          >
            {t('recorded.track_add')}
          </button>
          <button type="submit" class="secondary">{t('recorded.tracks_save')}</button>
        </div>
      {/if}
    </fieldset>
  </form>

  {#if editable}
    <FilePicker
      label={t(part.status ? 'recorded.replace_file' : 'recorded.send_file')}
      accept="audio/*"
      compact
      silent
      disabled={busy}
      onchange={picked}
    />
    <div class="row">
      <button
        type="button"
        class="ghost"
        disabled={busy || part.position === 0}
        onclick={() => onmove(-1)}
      >
        <ArrowUp size={18} strokeWidth={1.5} aria-hidden="true" />
        {t('recorded.up')}
      </button>
      <button type="button" class="ghost" disabled={busy || last} onclick={() => onmove(1)}>
        <ArrowDown size={18} strokeWidth={1.5} aria-hidden="true" />
        {t('recorded.down')}
      </button>
      <ConfirmButton
        label={t('recorded.remove')}
        warning={t('recorded.remove_warning')}
        disabled={busy}
        onconfirm={onremove}
      />
    </div>
  {/if}
</li>

<style>
  .part {
    display: grid;
    gap: 0.75rem;
  }

  .head {
    align-items: baseline;
  }

  h3 {
    margin: 0;
  }

  fieldset {
    display: grid;
    gap: 0.5rem;
    min-width: 0;
  }

  .track {
    display: flex;
    flex-wrap: wrap;
    align-items: end;
    gap: 0.5rem;
  }

  .check {
    display: flex;
    flex-direction: row;
    align-items: center;
    gap: 0.5rem;
  }
</style>
