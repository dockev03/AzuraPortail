<script lang="ts">
  import Bell from '@lucide/svelte/icons/bell';
  import CalendarPlus from '@lucide/svelte/icons/calendar-plus';
  import Headphones from '@lucide/svelte/icons/headphones';
  import Upload from '@lucide/svelte/icons/upload';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import AdWeekCard from '#lib/components/AdWeekCard.svelte';
  import AudienceCard from '#lib/components/AudienceCard.svelte';
  import DashboardBlocks from '#lib/components/DashboardBlocks.svelte';
  import ListenersCard from '#lib/components/ListenersCard.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import Programme from '#lib/components/Programme.svelte';
  import StatCard from '#lib/components/StatCard.svelte';
  import WeekOverview from '#lib/components/WeekOverview.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { adRights, hasStatistics } from '#lib/nav.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();

  const statistics = $derived(hasStatistics(data.session));
  const ads = $derived(adRights(data.session).read);

  const roles = $derived([...new Set(data.session.roles.map((grant) => grant.role))]);

  const looks = {
    toApprove: { icon: Headphones, tone: 'soon' },
    toProvide: { icon: Upload, tone: 'primary' },
    emptySlots: { icon: CalendarPlus, tone: 'muted' }
  } as const;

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

  {#if data.remindSetup}
    <Notice kind="warning">
      <p>{t('home.setup_pending')}</p>
      <a href={resolve('/settings/setup')}>{t('home.setup_resume')}</a>
    </Notice>
  {/if}

  <div class="dashboard">
    {#if roles.length > 0 && !data.session.otpSetupRequired}
      <div class={statistics ? 'third' : 'full'}><ListenersCard /></div>
      {#if statistics}
        <div class="two-thirds"><AudienceCard timeZone={page.data.branding.timeZone} /></div>
      {/if}
    {/if}

    {#if tiles.length > 0 || page.data.unread > 0}
      <div class="full stats">
        {#each tiles as tile (tile.name)}
          <StatCard
            label={t(`dashboard.${tile.name}`)}
            value={tile.count}
            hint={t('home.pending_count')}
            href="#{tile.name}"
            {...looks[tile.name]}
          />
        {/each}
        {#if page.data.unread > 0}
          <StatCard
            label={t('home.unread')}
            value={page.data.unread}
            hint={t('home.pending_count')}
            href={resolve('/notifications')}
            icon={Bell}
          />
        {/if}
      </div>
    {/if}

    {#if data.schedule}
      <div class="half">
        <Programme schedule={data.schedule} timeZone={page.data.branding.timeZone} />
      </div>
    {/if}
    {#if ads || data.board}
      <div class={['column', data.schedule ? 'half' : 'full']}>
        <!-- Chaque carte lit ses données : en échec, elle n'arrête pas le reste de la page. -->
        {#if ads}<AdWeekCard />{/if}
        {#if data.board}<DashboardBlocks board={data.board} />{/if}
      </div>
    {/if}
    {#if data.schedule}
      <div class="full"><WeekOverview schedule={data.schedule} /></div>
    {/if}
  </div>

  {#if !data.schedule && data.board}
    <Notice kind="warning">{t('home.schedule_unavailable')}</Notice>
  {/if}
</main>

<style>
  .dashboard {
    display: grid;
    grid-template-columns: repeat(12, minmax(0, 1fr));
    gap: var(--space);
    margin-block: var(--space);
  }

  /* La hauteur d'une rangée vaut pour ses deux cartes. */
  .dashboard > div {
    display: grid;
    align-content: stretch;
    min-width: 0;
  }

  .dashboard > div > :global(*) {
    margin-block: 0;
  }

  .full {
    grid-column: 1 / -1;
  }

  .third {
    grid-column: span 4;
  }

  .two-thirds {
    grid-column: span 8;
  }

  .half {
    grid-column: span 6;
  }

  .dashboard > .column {
    align-content: start;
    gap: var(--space);
  }

  .dashboard > .stats {
    grid-template-columns: repeat(auto-fit, minmax(min(9.5rem, 100%), 1fr));
    gap: var(--space);
  }

  @media (max-width: 70rem) {
    .third,
    .two-thirds,
    .half {
      grid-column: 1 / -1;
    }
  }
</style>
