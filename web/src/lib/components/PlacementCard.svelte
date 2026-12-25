<script lang="ts">
  import type { AdPlacement } from '#lib/api.ts';
  import { day } from '#lib/campaigns.ts';
  import Notice from '#lib/components/Notice.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { reasonsOf } from '#lib/placement.ts';

  let { placement }: { placement: AdPlacement } = $props();
  const until = $derived(day(placement.until));
</script>

<h2>{t('placement.heading')}</h2>
<div class="card row">
  <span>{t('placement.aired').replace('{count}', () => String(placement.aired))}</span>
  {#if placement.missed > 0}
    <span class="badge wait">
      {t('placement.missed').replace('{count}', () => String(placement.missed))}
    </span>
  {/if}
  {#if placement.rescheduled > 0}
    <span class="muted">
      {t('placement.rescheduled').replace('{count}', () => String(placement.rescheduled))}
    </span>
  {/if}
  {#if placement.madeGood > 0}
    <span class="muted">
      {t('placement.made_good').replace('{count}', () => String(placement.madeGood))}
    </span>
  {/if}
  {#if placement.awaiting > 0}
    <span class="muted">
      {t('placement.awaiting').replace('{count}', () => String(placement.awaiting))}
    </span>
  {/if}
  <span>
    {t('placement.upcoming')
      .replace('{count}', () => String(placement.upcoming))
      .replace('{date}', () => until)}
  </span>
  {#if placement.isPending}
    <span class="badge wait" role="status">{t('placement.pending')}</span>
  {/if}
</div>

{#if placement.missing > 0}
  <Notice kind="warning">
    {t('placement.missing')
      .replace('{count}', () => String(placement.missing))
      .replace('{date}', () => until)}
    <ul>
      {#each reasonsOf(placement) as [reason, count] (reason)}
        <li>{t(`placement.reason_${reason}`).replace('{count}', () => String(count))}</li>
      {/each}
    </ul>
  </Notice>
{:else if !placement.isPending && placement.upcoming > 0}
  <Notice kind="success">{t('placement.complete').replace('{date}', () => until)}</Notice>
{/if}
