<script lang="ts">
  import { ApiError, auditEntries, auditQuery, type AuditFilter } from '#lib/api.ts';
  import Empty from '#lib/components/Empty.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import { stationTime } from '#lib/date.ts';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import { page } from '$app/state';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();

  let form = $state<AuditFilter>({ from: '', to: '', actorId: '', action: '' });
  // Filtre réellement affiché : la suite et l'export le reprennent, pas la saisie en cours.
  let applied = $state.raw<AuditFilter>({});
  let entries = $derived(data.first.entries);
  let next = $derived(data.first.next);
  let error = $state('');
  let busy = $state(false);

  async function load(filter: AuditFilter, cursor?: string) {
    busy = true;
    error = '';
    try {
      const page = await auditEntries(filter, cursor);
      entries = cursor ? [...entries, ...page.entries] : page.entries;
      next = page.next;
      applied = filter;
    } catch (cause) {
      error = cause instanceof ApiError ? cause.message : errorMessage(undefined);
    } finally {
      busy = false;
    }
  }

  const json = (value: unknown) => JSON.stringify(value, null, 2);
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('audit.heading'))}</title>
</svelte:head>

<main>
  <PageHeader title={t('audit.heading')} />

  <form
    class="card row"
    onsubmit={(event) => {
      event.preventDefault();
      void load({ ...form });
    }}
  >
    <label>{t('audit.from')} <input type="date" bind:value={form.from} /></label>
    <label>{t('audit.to')} <input type="date" bind:value={form.to} /></label>
    <label>
      {t('audit.actor')}
      <select bind:value={form.actorId}>
        <option value="">{t('audit.all')}</option>
        {#each data.people as person (person.id)}
          <option value={person.id}>{person.name}</option>
        {/each}
      </select>
    </label>
    <label>
      {t('audit.action')}
      <select bind:value={form.action}>
        <option value="">{t('audit.all')}</option>
        {#each data.actions as action (action.code)}
          <option value={action.code}>{action.label}</option>
        {/each}
      </select>
    </label>
    <button disabled={busy}>{t('audit.filter')}</button>
  </form>

  <p>
    <a href="/api/audit/export?{auditQuery(applied)}" rel="external" download>
      {t('audit.export')}
    </a>
  </p>

  {#if error}
    <Notice kind="error">{error}</Notice>
  {/if}

  {#if entries.length === 0}
    <Empty text={t('audit.empty')} />
  {:else}
    <div class="card scroll">
      <table>
        <thead>
          <tr>
            <th scope="col">{t('audit.date')}</th>
            <th scope="col">{t('audit.actor')}</th>
            <th scope="col">{t('audit.action')}</th>
            <th scope="col">{t('audit.object')}</th>
            <th scope="col">{t('audit.details')}</th>
          </tr>
        </thead>
        <tbody>
          {#each entries as entry (entry.id)}
            <tr>
              <td>{stationTime(entry.at)}</td>
              <td>{entry.actor}</td>
              <td>{entry.actionLabel}</td>
              <td>{entry.object}</td>
              <td>
                {#if entry.before || entry.after}
                  <details>
                    <summary>{t('audit.details')}</summary>
                    {#if entry.before}
                      <p>{t('audit.before')}</p>
                      <pre>{json(entry.before)}</pre>
                    {/if}
                    {#if entry.after}
                      <p>{t('audit.after')}</p>
                      <pre>{json(entry.after)}</pre>
                    {/if}
                  </details>
                {/if}
              </td>
            </tr>
          {/each}
        </tbody>
      </table>
    </div>
  {/if}

  {#if next}
    <button type="button" disabled={busy} onclick={() => load(applied, next ?? undefined)}>
      {t('audit.more')}
    </button>
  {/if}
</main>
