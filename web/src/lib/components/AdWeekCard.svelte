<script lang="ts">
  import { adActivity, ApiError, type AiringWeek } from '#lib/api.ts';
  import AdWeekChart from '#lib/components/AdWeekChart.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import { fill } from '#lib/history.ts';
  import { airingTotal, sumAirings } from '#lib/home.ts';
  import { errorMessage, t } from '#lib/i18n/index.ts';

  let week = $state<AiringWeek>();
  let failure = $state<string>();
  let selected = $state(0);
  let attempt = $state(0);

  const sum = $derived(sumAirings(week?.days ?? []));

  $effect(() => {
    void attempt;
    adActivity()
      .then((value) => {
        week = value;
        selected = Math.max(
          0,
          value.days.findIndex((day) => day.date === value.today)
        );
      })
      .catch(
        (error) => (failure = errorMessage(error instanceof ApiError ? error.code : undefined))
      );
  });

  function retry() {
    failure = undefined;
    attempt++;
  }
</script>

<section class="card">
  <h2>{t('home.ads')}</h2>
  <p class="muted">{t('home.ads_subtitle')}</p>

  {#if failure}
    <Notice kind="error">{failure}</Notice>
    <button type="button" class="ghost" onclick={retry}>{t('home.card_retry')}</button>
  {:else if !week}
    <p class="muted" role="status">{t('history.loading')}</p>
  {:else if airingTotal(sum) === 0}
    <p class="empty">{t('home.ads_none')}</p>
  {:else}
    <!-- L'anneau : la part prouvée diffusée sur le total programmé. -->
    <div class="row">
      <svg viewBox="0 0 42 42" aria-hidden="true">
        <circle class="track" cx="21" cy="21" r="15.9155" />
        <circle
          class="aired"
          cx="21"
          cy="21"
          r="15.9155"
          stroke-dasharray="{(sum.aired / airingTotal(sum)) * 100} 100"
        />
        <text x="21" y="24">{sum.aired}</text>
      </svg>
      <div>
        <strong>
          {fill('home.ads_ring', { aired: String(sum.aired), total: String(airingTotal(sum)) })}
        </strong>
        <p class="muted">{fill('home.ads_total', { total: String(airingTotal(sum)) })}</p>
      </div>
    </div>
    <AdWeekChart days={week.days} {sum} {selected} onselect={(index) => (selected = index)} />
  {/if}
</section>

<style>
  section {
    margin-block: 0;
  }

  svg {
    width: 7rem;
  }

  circle {
    fill: none;
    stroke-width: 3;
  }

  .track {
    stroke: var(--surface-2);
  }

  .aired {
    stroke: var(--state-live);
    stroke-linecap: round;
    transform: rotate(-90deg);
    transform-origin: center;
    animation: ring 900ms ease-out;
  }

  @keyframes ring {
    from {
      stroke-dasharray: 0 100;
    }
  }

  text {
    fill: var(--text);
    font-size: 10px;
    font-weight: 600;
    text-anchor: middle;
  }
</style>
