<script lang="ts">
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import DashboardBlocks from '#lib/components/DashboardBlocks.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import Programme from '#lib/components/Programme.svelte';
  import WeekOverview from '#lib/components/WeekOverview.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();

  const roles = $derived([...new Set(data.session.roles.map((grant) => grant.role))]);

  // Un bloc nul : la personne n'y a pas droit, donc pas de tuile.
  const tiles = $derived(
    (['toApprove', 'toProvide', 'emptySlots'] as const).flatMap((name) => {
      const lines = data.board?.[name];
      return lines ? [{ name, count: lines.length }] : [];
    })
  );
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name)}</title>
</svelte:head>

<main>
  <PageHeader title={t('home.heading').replace('{name}', () => data.session.name)}>
    <div class="row">
      {#each roles as role (role)}
        <span class="badge">{t(`roles.${role}`)}</span>
      {/each}
    </div>
  </PageHeader>

  {#if data.session.otpSetupRequired}
    <Notice kind="warning">
      <p>{t('home.otp_required')}</p>
      <a href={resolve('/security')}>{t('home.otp_activate')}</a>
    </Notice>
  {:else if roles.length === 0}
    <Notice kind="warning">{t('home.no_role')}</Notice>
  {/if}

  <div class="tiles">
    {#each tiles as tile, rank (tile.name)}
      <a class={['card', 'featured', `tile-${rank + 1}`]} href="#{tile.name}">
        {t(`dashboard.${tile.name}`)}
        <span class="figure">{tile.count}</span>
      </a>
    {/each}
    {#if page.data.unread > 0}
      <a class="card featured tile-4" href={resolve('/notifications')}>
        {t('home.unread')}
        <span class="figure">{page.data.unread}</span>
      </a>
    {/if}
  </div>

  {#if data.board}
    <DashboardBlocks board={data.board} />
  {/if}

  {#if data.schedule}
    <div class="grid">
      <Programme schedule={data.schedule} timeZone={page.data.branding.timeZone} />
      <WeekOverview schedule={data.schedule} />
    </div>
  {:else if data.board}
    <Notice kind="warning">{t('home.schedule_unavailable')}</Notice>
  {/if}
</main>

<style>
  .tiles {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(min(13rem, 100%), 1fr));
    gap: var(--space);
    margin-block: var(--space);
  }

  .tiles a {
    margin: 0;
    text-decoration: none;
  }
</style>
