<script lang="ts">
  import { untrack } from 'svelte';
  import type { LocalTime, Sound } from '#lib/api.ts';
  import { t } from '#lib/i18n/index.ts';
  import { localTime } from '#lib/segments.ts';

  interface Props {
    sound: Sound;
    disabled: boolean;
    onsave: (expiry: LocalTime | null) => void;
  }

  let { sound, disabled, onsave }: Props = $props();

  let editing = $state(false);
  let date = $state(untrack(() => sound.expires?.date ?? ''));
  let time = $state(untrack(() => sound.expires?.time.slice(0, 5) ?? ''));

  function save(expiry: LocalTime | null) {
    editing = false;
    onsave(expiry);
  }
</script>

<div class="row full">
  <span class="muted">
    {sound.expires
      ? t('sounds.expires').replace('{date}', () =>
          localTime(sound.expires!.date, sound.expires!.time)
        )
      : t('sounds.no_expiry')}
  </span>
  {#if sound.canEdit && !editing}
    <button type="button" class="ghost" {disabled} onclick={() => (editing = true)}>
      {t('sounds.expiry_edit')}
    </button>
  {/if}
  {#if editing}
    <form
      class="row"
      onsubmit={(event) => {
        event.preventDefault();
        save({ date, time });
      }}
    >
      <input type="date" required aria-label={t('segments.date')} bind:value={date} />
      <input type="time" required aria-label={t('segments.time')} bind:value={time} />
      <button {disabled}>{t('common.save')}</button>
      {#if sound.expires}
        <button type="button" class="ghost" {disabled} onclick={() => save(null)}>
          {t('sounds.expiry_remove')}
        </button>
      {/if}
      <button type="button" class="ghost" onclick={() => (editing = false)}>
        {t('common.cancel')}
      </button>
    </form>
  {/if}
</div>

<style>
  .full {
    flex: 1 1 100%;
  }
</style>
