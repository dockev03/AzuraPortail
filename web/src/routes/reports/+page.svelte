<script lang="ts">
  import { goto } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { reportLink, reportQuery, sending } from '#lib/reports.ts';
  import { clockTime, dayOf } from '#lib/statistics.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const list = $derived(data.reports);
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('reports.heading'))}</title>
</svelte:head>

<main>
  <PageHeader title={t('reports.heading')} subtitle={t('reports.subtitle')} />

  <form
    class="card row"
    onsubmit={(event) => {
      event.preventDefault();
      const values = new FormData(event.currentTarget);
      const value = (name: string) => String(values.get(name));
      void goto(resolve(`/reports?${reportQuery({ from: value('from'), to: value('to') })}`), {
        reset: false
      });
    }}
  >
    <label>{t('quota.from')} <input type="date" name="from" required value={list.from} /></label>
    <label>{t('quota.to')} <input type="date" name="to" required value={list.to} /></label>
    <button>{t('quota.show')}</button>
  </form>

  {#if list.items.length === 0}
    <p class="empty">{t('reports.empty')}</p>
  {:else}
    <div class="card scroll">
      <table>
        <thead>
          <tr>
            <th>{t('statistics.when')}</th>
            <th>{t('reports.show')}</th>
            <th>{t('reports.sending')}</th>
            <th>{t('reports.file')}</th>
          </tr>
        </thead>
        <tbody>
          {#each list.items as report (`${report.date}|${report.key}`)}
            <tr>
              <td>{dayOf(report.start)} {clockTime(report.start)} – {clockTime(report.end)}</td>
              <td>{report.show}</td>
              <td>
                {t(sending(report))}
                {#if report.complete === false}
                  <span class="badge wait">{t('reports.incomplete')}</span>
                {/if}
              </td>
              <td>
                <a class="button ghost" href={reportLink(report)} rel="external" download>
                  {t('reports.download')}
                </a>
              </td>
            </tr>
          {/each}
        </tbody>
      </table>
    </div>
  {/if}
  <p class="muted">{t('reports.help')}</p>
</main>
