<script lang="ts">
  import { ApiError } from '#lib/api.ts';
  import Notice from '#lib/components/Notice.svelte';
  import {
    breakdownQuery,
    csvPath,
    type Dimension,
    dimensions,
    fill,
    history,
    type Line,
    lineLabel,
    percent,
    type Period,
    periodLabel,
    type Span
  } from '#lib/history.ts';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import { figure } from '#lib/statistics.ts';

  interface Props {
    showId: string;
    span: Span;
    period: Period;
  }

  let { showId, span, period }: Props = $props();

  const shortList = 20;
  let dimension = $state<Dimension>('country');
  let lines = $state.raw<Line[] | null>(null);
  let error = $state('');
  let all = $state(false);

  const query = $derived(breakdownQuery(showId, span, period.figures.startsOn, dimension));
  const isHole = $derived(period.figures.audience === null);
  const largest = $derived(Math.max(1, ...(lines ?? []).map((line) => line.counts.listeners)));

  $effect(() => {
    const wanted = query;
    lines = null;
    error = '';
    all = false;
    if (isHole) return;
    let stale = false;
    // Court délai : tenir une flèche sur la courbe ne lance pas un appel par période.
    const timer = setTimeout(async () => {
      try {
        const found = (await history(wanted)).periods[0]?.breakdown ?? [];
        if (!stale) lines = found;
      } catch (cause) {
        if (!stale) error = cause instanceof ApiError ? cause.message : errorMessage(undefined);
      }
    }, 250);
    return () => {
      stale = true;
      clearTimeout(timer);
    };
  });
</script>

<section class="card">
  <h2>{t('history.breakdown')}</h2>
  <p class="muted">
    {fill('history.breakdown_of', { period: periodLabel(span, period.figures) })}
    {#if !isHole}
      {fill('history.coverage_of', {
        share: percent(period.figures.coverage) ?? t('statistics.unknown')
      })}
    {/if}
  </p>

  <div class="row filters" role="group" aria-label={t('history.breakdown')}>
    {#each dimensions as value (value)}
      <button type="button" aria-pressed={dimension === value} onclick={() => (dimension = value)}>
        {t(`history.dimension_${value}`)}
      </button>
    {/each}
  </div>

  <div aria-live="polite" aria-busy={!isHole && !lines && !error}>
    {#if isHole}
      <p class="empty">{t(`history.cause_${period.figures.cause ?? 'no_record'}`)}</p>
    {:else if error}
      <Notice kind="error">{error}</Notice>
    {:else if !lines}
      <p class="empty">{t('history.loading')}</p>
    {:else if lines.length === 0}
      <p class="empty">
        {t(dimension === 'bot' ? 'history.no_bots' : 'history.nobody')}
      </p>
    {/if}
  </div>

  {#if lines && lines.length > 0}
    <div class="scroll">
      <table>
        <thead>
          <tr>
            <th scope="col">{t(`history.dimension_${dimension}`)}</th>
            <th scope="col">
              {t(dimension === 'bot' ? 'history.bots' : 'history.metric_listeners')}
            </th>
            <th scope="col">{t('history.metric_connections')}</th>
            <th scope="col">{t('history.metric_hours')}</th>
          </tr>
        </thead>
        <tbody>
          {#each all ? lines : lines.slice(0, shortList) as line (`${line.country}|${line.region}|${line.value}`)}
            {const label = $derived(lineLabel(dimension, line))}
            <tr>
              <th scope="row">
                {label.name}
                {#if label.detail}<span class="muted">{label.detail}</span>{/if}
                <span class="bar" style:width="{(line.counts.listeners / largest) * 100}%"></span>
              </th>
              <td>{figure(line.counts.listeners, '')}</td>
              <td>{figure(line.counts.connections, '')}</td>
              <td>{figure(line.counts.listenSeconds / 3600, '')}</td>
            </tr>
          {/each}
        </tbody>
      </table>
    </div>
    {#if !all && lines.length > shortList}
      <button type="button" class="ghost" onclick={() => (all = true)}>
        {fill('history.show_all', { count: String(lines.length) })}
      </button>
    {/if}
  {/if}
  <p>
    <a class="button ghost" href={csvPath(query)} rel="external" download>
      {t('history.csv_breakdown')}
    </a>
  </p>
</section>

<style>
  tbody th {
    width: 50%;
    font-weight: 400;
  }

  .bar {
    display: block;
    min-width: 2px;
    height: 6px;
    margin-top: 0.25rem;
    border-radius: 0 4px 4px 0;
    background: var(--color-accent-text);
  }
</style>
