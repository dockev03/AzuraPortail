<script lang="ts">
  import { goto } from '$app/navigation';
  import { resolve } from '$app/paths';
  import type { AdPlan } from '#lib/api.ts';
  import { day } from '#lib/campaigns.ts';
  import Empty from '#lib/components/Empty.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { stationTime } from '#lib/on-air.ts';
  import { isAired, seconds } from '#lib/placement.ts';

  let { plan }: { plan: AdPlan } = $props();

  const show = (date: string) => {
    if (date) void goto(resolve(`/ad-breaks?date=${date}`), { reset: false });
  };
</script>

<h2>{t('ad_plan.heading')}</h2>
<div class="row">
  <label>
    {t('ad_plan.date')}
    <input type="date" value={plan.date} onchange={(event) => show(event.currentTarget.value)} />
  </label>
  <span class="muted">{t('ad_plan.until').replace('{date}', () => day(plan.until))}</span>
  {#if plan.isPending}
    <span class="badge wait" role="status">{t('placement.pending')}</span>
  {/if}
</div>

{#if plan.breaks.length === 0}
  <Empty text={t('ad_plan.empty')} />
{:else}
  <ul class="list-plain">
    {#each plan.breaks as screen (screen.id)}
      <li class="card">
        <div class="row">
          <strong>{stationTime(screen.dueAt)} · {screen.name}</strong>
          {#if screen.isFrozen}
            <span class="badge">{t('ad_plan.frozen')}</span>
          {/if}
          {#if isAired(screen)}
            <span class="muted">
              {t('ad_plan.filled')
                .replace('{filled}', () => String(seconds(screen.filledMs)))
                .replace('{max}', () => String(screen.maxSeconds))}
            </span>
          {:else}
            <span class="badge wait">{t('ad_plan.not_aired')}</span>
          {/if}
          {#if screen.issue}
            <span class="muted">{t(`ad_plan.issue_${screen.issue}`)}</span>
          {/if}
        </div>
        {#if screen.spots.length > 0}
          <ol>
            {#each screen.spots as spot (spot.campaignId)}
              <li class={{ withdrawn: spot.status === 'cancelled' }}>
                <a href={resolve('/campaigns/[id]', { id: spot.campaignId })}>{spot.campaign}</a>
                · {spot.advertiser} · {spot.spot} · {seconds(spot.durationMs)} s
                {#if spot.isMakeGood}
                  <span class="badge">{t('ad_plan.make_good')}</span>
                {/if}
                {#if spot.status !== 'planned'}
                  <span
                    class={[
                      'badge',
                      { ok: spot.status === 'aired', wait: spot.status === 'missed' }
                    ]}
                  >
                    {t(`ad_plan.status_${spot.status}`)}
                  </span>
                {/if}
              </li>
            {/each}
          </ol>
        {/if}
      </li>
    {/each}
  </ul>
{/if}

<style>
  ol {
    margin: 0.5rem 0 0;
  }

  .withdrawn {
    color: var(--text-muted);
  }
</style>
