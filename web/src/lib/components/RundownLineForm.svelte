<script lang="ts">
  import { untrack } from 'svelte';
  import type { RundownContent, RundownSheet } from '#lib/api.ts';
  import { t } from '#lib/i18n/index.ts';
  import { formatDuration, parseDuration } from '#lib/rundown.ts';

  interface Props {
    initial: RundownContent;
    sounds: RundownSheet['sounds'];
    submit: string;
    busy: boolean;
    onsave: (content: RundownContent) => void;
    oncancel?: () => void;
  }

  let { initial, sounds, submit, busy, onsave, oncancel }: Props = $props();

  const TYPES = ['mic', 'title', 'sound', 'note'] as const;
  let type = $state(untrack(() => initial.type));
  let label = $state(untrack(() => initial.label));
  let artist = $state(untrack(() => initial.artist ?? ''));
  let duration = $state(untrack(() => formatDuration(initial.durationSeconds)));
  let fixed = $state(untrack(() => initial.fixedTime ?? ''));
  let toCut = $state(untrack(() => initial.toCut));
  let soundId = $state(untrack(() => initial.audioAssetId ?? ''));

  const seconds = $derived(parseDuration(duration));
  // Le son d'une ligne peut ne plus être proposé : il reste celui de la ligne.
  const kept = $derived(
    initial.audioAssetId !== null && !sounds.some((sound) => sound.id === initial.audioAssetId)
  );
  const valid = $derived(
    type === 'sound' ? soundId !== '' : label.trim() !== '' && seconds !== null
  );
</script>

<form
  onsubmit={(event) => {
    event.preventDefault();
    if (!valid) return;
    onsave({
      type,
      label,
      artist: type === 'title' ? artist || null : null,
      durationSeconds: type === 'sound' ? 0 : (seconds ?? 0),
      fixedTime: fixed || null,
      toCut,
      audioAssetId: type === 'sound' ? soundId : null
    });
  }}
>
  <div class="row">
    <label>
      {t('rundown.type')}
      <select bind:value={type} disabled={initial.label !== ''}>
        {#each TYPES as value (value)}
          <option {value}>{t(`rundown.type_${value}`)}</option>
        {/each}
      </select>
    </label>
    {#if type === 'sound'}
      <label>
        {t('rundown.sound')}
        <select bind:value={soundId} required>
          <option value="" disabled>{t('rundown.sound_choose')}</option>
          {#if kept}
            <option value={initial.audioAssetId}>{initial.label}</option>
          {/if}
          {#each sounds as sound (sound.id)}
            <option value={sound.id}>
              {sound.title} ({formatDuration(sound.durationSeconds)})
            </option>
          {/each}
        </select>
      </label>
    {/if}
    <label class="wide">
      {t(type === 'note' ? 'rundown.note' : 'rundown.label')}
      <input bind:value={label} maxlength={type === 'note' ? 2000 : 200} />
    </label>
    {#if type === 'title'}
      <label>
        {t('rundown.artist')}
        <input bind:value={artist} maxlength="200" />
      </label>
    {/if}
    {#if type !== 'sound'}
      <label class="short">
        {t('rundown.duration')}
        <input
          bind:value={duration}
          inputmode="numeric"
          title={t('rundown.duration_hint')}
          aria-invalid={seconds === null}
        />
      </label>
    {/if}
    <label class="short">
      {t('rundown.fixed')}
      <input type="time" step="1" bind:value={fixed} />
    </label>
    <label class="check">
      <input type="checkbox" bind:checked={toCut} />
      {t('rundown.to_cut')}
    </label>
  </div>
  <div class="row">
    <button disabled={busy || !valid}>{submit}</button>
    {#if oncancel}
      <button type="button" class="ghost" onclick={oncancel}>{t('common.cancel')}</button>
    {/if}
  </div>
</form>

<style>
  form {
    display: grid;
    gap: 0.5rem;
  }

  .row {
    align-items: flex-end;
  }

  .wide {
    flex: 1 1 14rem;
  }

  .short {
    max-width: 9rem;
  }
</style>
