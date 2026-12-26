<script lang="ts">
  import { untrack } from 'svelte';
  import type { ScheduleSlot, Show } from '#lib/api.ts';
  import type { Clock } from '#lib/clocks.ts';
  import BlockFields from '#lib/components/BlockFields.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { durationBetween, endOf, isOnStep, WEEK } from '#lib/schedule.ts';

  interface Props {
    slot: ScheduleSlot;
    isNew: boolean;
    shows: Show[];
    clocks: Clock[];
    onsave: (slot: ScheduleSlot) => void;
    onremove: () => void;
    oncancel: () => void;
  }

  let { slot, isNew, shows, clocks, onsave, onremove, oncancel }: Props = $props();

  let day = $state(untrack(() => slot.day));
  let start = $state(untrack(() => slot.time.slice(0, 5)));
  let end = $state(untrack(() => endOf(slot)));
  let kind = $state(untrack(() => slot.kind));
  let showId = $state(untrack(() => slot.showId ?? ''));
  let clockId = $state(untrack(() => slot.clockId ?? ''));

  const valid = $derived(isOnStep(start) && isOnStep(end) && (kind === 'music' || showId !== ''));
</script>

<form
  class="card"
  onsubmit={(event) => {
    event.preventDefault();
    if (!valid) return;
    onsave({
      ...slot,
      day,
      time: start,
      durationMinutes: durationBetween(start, end),
      kind,
      showId: showId || null,
      clockId: (kind === 'music' && clockId) || null
    });
  }}
>
  <h2>{t(isNew ? 'schedule.add' : 'schedule.edit')}</h2>
  <label class="day">
    {t('schedule.day')}
    <select bind:value={day}>
      {#each WEEK as value (value)}
        <option {value}>{t(`schedule.${value}`)}</option>
      {/each}
    </select>
  </label>
  <BlockFields {shows} {clocks} bind:start bind:end bind:kind bind:showId bind:clockId />
  <div class="row">
    <button disabled={!valid}>{t('common.save')}</button>
    {#if !isNew}
      <button type="button" class="danger" onclick={onremove}>{t('schedule.remove')}</button>
    {/if}
    <button type="button" class="ghost" onclick={oncancel}>{t('common.cancel')}</button>
  </div>
</form>

<style>
  .day {
    max-width: 12rem;
    margin-bottom: 0.5rem;
  }
</style>
