<script lang="ts">
  import type { ScheduleKind, Show } from '#lib/api.ts';
  import { t } from '#lib/i18n/index.ts';

  interface Props {
    shows: Show[];
    kind: ScheduleKind;
    showId: string;
    start: string;
    end: string;
  }

  let {
    shows,
    kind = $bindable(),
    showId = $bindable(),
    start = $bindable(),
    end = $bindable()
  }: Props = $props();
</script>

<div class="row">
  <label>
    {t('schedule.start')}
    <input type="time" step="300" required bind:value={start} />
  </label>
  <label>
    {t('schedule.end')}
    <input type="time" step="300" required bind:value={end} />
  </label>
  <label>
    {t('schedule.kind')}
    <select bind:value={kind}>
      {#each ['live', 'recorded', 'music'] as const as value (value)}
        <option {value}>{t(`schedule.kind_${value}`)}</option>
      {/each}
    </select>
  </label>
  <label>
    {t('schedule.show')}
    <select bind:value={showId} required={kind !== 'music'}>
      <option value="">{t('schedule.no_show')}</option>
      {#each shows as show (show.id)}
        <option value={show.id}>{show.name}</option>
      {/each}
    </select>
  </label>
</div>
<p class="muted">{t('schedule.end_hint')}</p>
{#if shows.length === 0}
  <p class="muted">{t('schedule.no_program')}</p>
{/if}
