<script lang="ts">
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import DashboardBlocks from '#lib/components/DashboardBlocks.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { navItems, route } from '#lib/nav.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();

  const roles = $derived([...new Set(data.session.roles.map((grant) => grant.role))]);
  const links = $derived(navItems(data.session).filter((item) => item.path !== '/'));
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

  {#if data.board}
    <DashboardBlocks board={data.board} />
  {/if}

  <section class="grid">
    {#if page.data.unread > 0}
      <div class="card featured">
        {t('home.unread')}
        <span class="figure">{page.data.unread}</span>
        <a href={resolve('/notifications')}>{t('home.unread_action')}</a>
      </div>
    {/if}
    {#each links as item (item.path)}
      <a class="card" href={resolve(route(item.path))}>{t(item.label)}</a>
    {/each}
  </section>
</main>
