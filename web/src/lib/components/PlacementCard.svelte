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
  <span>{t('placement.past').replace('{count}', () => String(placement.past))}</span>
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
