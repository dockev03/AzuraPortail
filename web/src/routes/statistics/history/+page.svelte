<script lang="ts">
  import { goto } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import Empty from '#lib/components/Empty.svelte';
  import HistoryBreakdown from '#lib/components/HistoryBreakdown.svelte';
  import HistoryChart from '#lib/components/HistoryChart.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import StatisticsTabs from '#lib/components/StatisticsTabs.svelte';
  import {
    type Average,
    csvPath,
    type Figures,
    fill,
    historyQuery,
    measure,
    type Metric,
    metrics,
    percent,
    periodLabel,
    type Span,
    spans,
    startPeriod,
    startSpan
  } from '#lib/history.ts';
  import { t } from '#lib/i18n/index.ts';
  import { difference, figure } from '#lib/statistics.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();

  let metric = $state<Metric>('listeners');
  const periods = $derived(data.history?.periods ?? []);
  let selected = $derived(startPeriod(periods));
  const period = $derived(periods[selected]);
  const compare = $derived(data.filter.compare);

  // Les dates montrées sont celles des périodes entières réellement lues.
  const from = $derived(data.filter.from || (periods[0]?.figures.startsOn ?? ''));
  const to = $derived(data.filter.to || (periods.at(-1)?.figures.endsOn ?? ''));

  const unknown = t('statistics.unknown');
  const count = (figures: Figures | null, of: Metric) =>
    figure(measure(figures?.audience, of), unknown);
  const share = (value: number | null) => percent(value) ?? unknown;
  const average = (value: Average, of: Metric) =>
    of === 'hours' ? (value.listenSeconds === null ? null : value.listenSeconds / 3600) : value[of];
  const averageOn = (value: Average) =>
    fill('history.average_on', {
      days: String(value.days),
      calendar: String(value.calendarDays),
      share: share(value.coverage)
    });

  function submit(event: SubmitEvent & { currentTarget: HTMLFormElement }) {
    event.preventDefault();
    const values = new FormData(event.currentTarget);
    const value = (name: string) => String(values.get(name) ?? '');
    const query = historyQuery({
      showId: value('showId'),
      span: value('span') as Span,
      from: value('from'),
      to: value('to'),
      compare: values.has('compare')
    });
    void goto(resolve(`/statistics/history?${query}`), { reset: false });
  }

  /** Trente jours vus par mois ne donneraient que deux points : la durée habituelle revient. */
  function clearDates(form: HTMLFormElement | null) {
    for (const name of ['from', 'to']) {
      const field = form?.elements.namedItem(name);
      if (field instanceof HTMLInputElement) field.value = '';
    }
  }

  /** Une émission vue par jour ne montre presque que des trous : la semaine est proposée. */
  function proposeSpan({ value, form }: HTMLSelectElement) {
    const span = form?.elements.namedItem('span');
    if (!value || !(span instanceof HTMLSelectElement) || span.value !== 'day') return;
    span.value = startSpan('', value);
    clearDates(form);
  }
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('history.heading'))}</title>
</svelte:head>

<main>
  <PageHeader title={t('history.heading')} subtitle={t('history.subtitle')} />
  <StatisticsTabs />

  {#if !data.scopes.canSeeStation && data.scopes.shows.length === 0}
    <Empty text={t('history.no_scope')} />
  {:else}
    {#key data}
      <form class="card row" onsubmit={submit}>
        <label>
          {t('history.scope')}
          <select
            name="showId"
            value={data.filter.showId}
            onchange={(event) => proposeSpan(event.currentTarget)}
          >
            {#if data.scopes.canSeeStation}<option value="">{t('history.station')}</option>{/if}
            {#each ['program', 'segment'] as const as kind (kind)}
              {const shows = $derived(data.scopes.shows.filter((show) => show.kind === kind))}
              {#if shows.length > 0}
                <optgroup label={t(`history.kind_${kind}`)}>
                  {#each shows as show (show.id)}
                    <option value={show.id}>{show.name}</option>
                  {/each}
                </optgroup>
              {/if}
            {/each}
          </select>
        </label>
        <label>
          {t('history.span')}
          <select
            name="span"
            value={data.filter.span}
            onchange={(event) => clearDates(event.currentTarget.form)}
          >
            {#each spans as span (span)}
              <option value={span}>{t(`history.span_${span}`)}</option>
            {/each}
          </select>
        </label>
        <label>{t('quota.from')} <input type="date" name="from" value={from} /></label>
        <label>{t('quota.to')} <input type="date" name="to" value={to} /></label>
        <label class="check">
          <input type="checkbox" name="compare" checked={compare} />
          {t('history.compare')}
        </label>
        <button>{t('quota.show')}</button>
        <p class="muted hint">{t('history.dates_hint')}</p>
      </form>
    {/key}

    {#if data.error}<Notice kind="error">{data.error}</Notice>{/if}

    {#if data.history && period}
      {const summary = $derived(data.history.dailyAverage)}
      {const summaryBefore = $derived(data.history.yearBeforeDailyAverage)}
      <section class="card">
        <h2>{t('history.average')}</h2>
        {#if summary.days === 0}
          <p class="empty">{t('history.average_none')}</p>
        {:else}
          <dl class="grid">
            {#each metrics as of (of)}
              <div>
                <dt>{t(`history.metric_${of}`)}</dt>
                <dd class="figure">{figure(average(summary, of), unknown)}</dd>
                {#if summaryBefore && summaryBefore.days > 0}
                  <dd class="muted">
                    {t('history.year_before')} : {figure(average(summaryBefore, of), unknown)}
                  </dd>
                {/if}
              </div>
            {/each}
          </dl>
          <p class="muted">{averageOn(summary)}</p>
        {/if}
        {#if summaryBefore}
          <p class="muted">
            {t('history.year_before')} : {summaryBefore.days === 0
              ? t('history.average_none')
              : averageOn(summaryBefore)}
          </p>
        {/if}
      </section>

      <section class="card">
        <div class="page-header">
          <h2>{data.history.showName ?? t('history.station')}</h2>
          <a
            class="button ghost"
            href={csvPath(historyQuery({ ...data.filter, from, to }))}
            rel="external"
            download
          >
            {t('history.csv')}
          </a>
        </div>
        <div class="row filters" role="group" aria-label={t('history.metric')}>
          {#each metrics as of (of)}
            <button type="button" aria-pressed={metric === of} onclick={() => (metric = of)}>
              {t(`history.metric_${of}`)}
            </button>
          {/each}
        </div>
        <HistoryChart
          {periods}
          span={data.history.span}
          {metric}
          {selected}
          onselect={(index) => (selected = index)}
        />
      </section>

      <section class="card">
        <h2>{periodLabel(data.history.span, period.figures)}</h2>
        <div class="grid">
          {#snippet side(title: string, figures: Figures)}
            <div>
              <h3>{title}</h3>
              {#if figures.audience}
                <dl class="facts">
                  {#each metrics as of (of)}
                    <dt>{t(`history.metric_${of}`)}</dt>
                    <dd>{count(figures, of)}</dd>
                  {/each}
                  <dt>{t('history.coverage')}</dt>
                  <dd>{share(figures.coverage)}</dd>
                  <dt>{t('history.air_time')}</dt>
                  <dd>
                    {figure(
                      figures.airSeconds === null ? null : figures.airSeconds / 3600,
                      unknown
                    )}
                  </dd>
                </dl>
              {:else}
                <p>
                  <strong>{t('history.gap')}</strong> :
                  {t(`history.cause_${figures.cause ?? 'no_record'}`)}
                </p>
              {/if}
            </div>
          {/snippet}
          {@render side(t('history.audience'), period.figures)}
          {#if period.figures.bots}
            <div>
              <h3>{t('history.bots_apart')}</h3>
              <dl class="facts">
                <dt>{t('history.bots')}</dt>
                <dd>{figure(period.figures.bots.listeners, unknown)}</dd>
                <dt>{t('history.metric_connections')}</dt>
                <dd>{figure(period.figures.bots.connections, unknown)}</dd>
                <dt>{t('history.metric_hours')}</dt>
                <dd>{figure(measure(period.figures.bots, 'hours'), unknown)}</dd>
              </dl>
            </div>
          {/if}
          {#if period.yearBefore}
            {@render side(
              `${t('history.year_before')} (${periodLabel(data.history.span, period.yearBefore)})`,
              period.yearBefore
            )}
          {/if}
          {#if compare}
            <div>
              <h3>{t('statistics.delta')}</h3>
              {#if period.delta}
                <dl class="facts">
                  {#each metrics as of (of)}
                    <dt>{t(`history.metric_${of}`)}</dt>
                    <dd>
                      {difference(
                        measure(period.delta, of),
                        measure(period.yearBefore?.audience, of)
                      )}
                    </dd>
                  {/each}
                </dl>
              {:else}
                <p>{t('history.no_delta')}</p>
              {/if}
            </div>
          {/if}
        </div>
      </section>

      <HistoryBreakdown showId={data.filter.showId} span={data.history.span} {period} />

      <details class="card">
        <summary>{t('history.table')}</summary>
        <div class="scroll">
          <table>
            <thead>
              <tr>
                <th scope="col">{t('history.period')}</th>
                {#each metrics as of (of)}<th scope="col">{t(`history.metric_${of}`)}</th>{/each}
                <th scope="col">{t('history.coverage')}</th>
                <th scope="col">{t('history.bots')}</th>
                {#if compare}
                  {#each metrics as of (of)}
                    <th scope="col">{t(`history.metric_${of}`)}, {t('history.year_before')}</th>
                  {/each}
                  <th scope="col">{t('history.coverage')}, {t('history.year_before')}</th>
                  {#each metrics as of (of)}
                    <th scope="col">{t('statistics.delta')}, {t(`history.metric_${of}`)}</th>
                  {/each}
                {/if}
              </tr>
            </thead>
            <tbody>
              {#snippet cells(figures: Figures)}
                {#if figures.audience}
                  {#each metrics as of (of)}<td>{count(figures, of)}</td>{/each}
                {:else}
                  <td colspan="3">{t(`history.cause_${figures.cause ?? 'no_record'}`)}</td>
                {/if}
                <td>{percent(figures.coverage) ?? '–'}</td>
              {/snippet}
              {#each periods as row (row.figures.startsOn)}
                <tr>
                  <th scope="row">{periodLabel(data.history.span, row.figures)}</th>
                  {@render cells(row.figures)}
                  <td>{figure(row.figures.bots?.listeners ?? null, '–')}</td>
                  {#if compare && row.yearBefore}
                    {@render cells(row.yearBefore)}
                    {#each metrics as of (of)}
                      <td>
                        {difference(measure(row.delta, of), measure(row.yearBefore.audience, of)) ??
                          '–'}
                      </td>
                    {/each}
                  {/if}
                </tr>
              {/each}
            </tbody>
          </table>
        </div>
      </details>
      <p class="muted">{t('history.help')}</p>
    {/if}
  {/if}
</main>

<style>
  .hint {
    flex-basis: 100%;
    margin: 0;
  }

  h3 {
    margin-block: 0 0.5rem;
    font-size: 1rem;
    font-weight: 500;
  }

  dl,
  dd {
    margin: 0;
  }

  .facts {
    display: grid;
    grid-template-columns: 1fr auto;
    gap: 0.25rem 1rem;
    font-variant-numeric: tabular-nums;
  }

  .facts dt {
    color: var(--text-muted);
  }

  tbody th {
    font-weight: 400;
    white-space: nowrap;
  }
</style>
