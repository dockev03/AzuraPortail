<script lang="ts">
  import { goto } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import StatisticsTabs from '#lib/components/StatisticsTabs.svelte';
  import { t } from '#lib/i18n/index.ts';
  import {
    audienceQuery,
    audienceViews,
    clockTime,
    dayOf,
    difference,
    figure
  } from '#lib/statistics.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const report = $derived(data.audience);
  const views = $derived(audienceViews.filter((view) => view !== 'hour' || report.canSeeHours));
  const current = $derived(
    audienceQuery({
      view: report.view,
      from: report.from,
      to: report.to,
      weeks: String(report.weeks)
    })
  );

  const show = (view: string, from: string, to: string, weeks: string) =>
    goto(resolve(`/statistics?${audienceQuery({ view, from, to, weeks })}`), { reset: false });
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('statistics.heading'))}</title>
</svelte:head>

<main>
  <PageHeader title={t('statistics.heading')} subtitle={t('statistics.subtitle')} />
  <StatisticsTabs />

  <form
    class="card row"
    onsubmit={(event) => {
      event.preventDefault();
      const values = new FormData(event.currentTarget);
      const value = (name: string) => String(values.get(name));
      void show(value('view'), value('from'), value('to'), value('weeks'));
    }}
  >
    <label>
      {t('statistics.view')}
      <select name="view" value={report.view}>
        {#each views as view (view)}
          <option value={view}>{t(`statistics.view_${view}`)}</option>
        {/each}
      </select>
    </label>
    <label>{t('quota.from')} <input type="date" name="from" required value={report.from} /></label>
    <label>{t('quota.to')} <input type="date" name="to" required value={report.to} /></label>
    <label>
      {t('statistics.weeks')}
      <input type="number" name="weeks" required min="1" max="12" value={report.weeks} />
    </label>
    <button>{t('quota.show')}</button>
    <a class="button ghost" href="/api/statistics/audience/csv?{current}" rel="external" download>
      {t('statistics.csv')}
    </a>
  </form>

  {#if report.rows.length === 0}
    <p class="empty">{t('statistics.empty')}</p>
  {:else}
    <div class="card scroll">
      <table>
        <thead>
          <tr>
            <th>{t('statistics.when')}</th>
            {#if report.view !== 'hour'}<th>{t('statistics.label')}</th>{/if}
            <th>{t('statistics.average')}</th>
            <th>{t('statistics.maximum')}</th>
            <th>{t('statistics.reference')}</th>
            <th>{t('statistics.delta')}</th>
          </tr>
        </thead>
        <tbody>
          {#each report.rows as row (`${row.start}|${row.showId}|${row.label}`)}
            <tr>
              <td>{dayOf(row.start)} {clockTime(row.start)} – {clockTime(row.end)}</td>
              {#if report.view !== 'hour'}<td>{row.label}</td>{/if}
              <td>
                <strong>{figure(row.average, t('statistics.unknown'))}</strong>
                {#if row.incomplete && row.average !== null}
                  <span class="badge wait">
                    {t('statistics.coverage')
                      .replace('{taken}', () => String(row.taken))
                      .replace('{expected}', () => String(row.expected))}
                  </span>
                {/if}
              </td>
              <td>{figure(row.maximum, t('statistics.unknown'))}</td>
              <td>
                {figure(row.reference, t('statistics.unknown'))}
                {#if row.reference !== null}
                  <span class="muted">
                    {t('statistics.on_weeks').replace('{count}', () => String(row.referenceWeeks))}
                  </span>
                {/if}
              </td>
              <td>{difference(row.delta, row.reference) ?? '–'}</td>
            </tr>
          {/each}
        </tbody>
      </table>
    </div>
  {/if}
  <p class="muted">{t('statistics.help')}</p>
</main>
