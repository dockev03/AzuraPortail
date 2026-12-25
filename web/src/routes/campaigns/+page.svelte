<script lang="ts">
  /* eslint-disable svelte/no-navigation-without-resolve -- fichiers servis par l'API, pas des pages */
  import Plus from '@lucide/svelte/icons/plus';
  import { goto } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import { createCampaign, type CampaignSheet } from '#lib/api.ts';
  import { day, sheetOf } from '#lib/campaigns.ts';
  import CampaignForm from '#lib/components/CampaignForm.svelte';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { closureFileUrl } from '#lib/proof.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();
  let adding = $state(false);

  const pending = $derived(data.campaigns.reduce((total, c) => total + c.pendingSpots, 0));

  const create = (sheet: CampaignSheet) =>
    actions.run(async () => {
      const { id } = await createCampaign(sheet);
      await goto(resolve('/campaigns/[id]', { id }));
    });
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('campaigns.heading'))}</title>
</svelte:head>

<main>
  <PageHeader
    title={t('campaigns.heading')}
    subtitle={t('campaigns.summary')
      .replace('{count}', () => String(data.campaigns.length))
      .replace('{pending}', () => String(pending))}
  >
    {#if data.canWrite && data.advertisers.length > 0}
      <button type="button" onclick={() => (adding = true)}>
        <Plus size={18} strokeWidth={1.5} aria-hidden="true" />
        {t('campaigns.add')}
      </button>
    {/if}
  </PageHeader>

  <Messages {actions} />

  {#if data.canWrite && data.advertisers.length === 0}
    <Notice kind="warning">{t('campaigns.need_advertiser')}</Notice>
  {/if}

  {#if adding}
    <CampaignForm
      initial={sheetOf(undefined, data.advertisers[0]?.id)}
      advertisers={data.advertisers}
      disabled={actions.busy}
      onsave={create}
      oncancel={() => (adding = false)}
    />
  {/if}

  {#if data.campaigns.some((item) => item.phase === 'closed')}
    <div class="card row">
      <a class="button ghost" href={closureFileUrl('csv')} download>{t('closure.all_csv')}</a>
      <a class="button ghost" href={closureFileUrl('json')} download>{t('closure.all_json')}</a>
    </div>
  {/if}

  {#if data.campaigns.length === 0}
    <Empty text={t('campaigns.empty')} />
  {:else}
    <ul class="list-plain">
      {#each data.campaigns as item (item.id)}
        <li class="card row">
          <a href={resolve('/campaigns/[id]', { id: item.id })}><strong>{item.name}</strong></a>
          <span class="badge">{item.advertiser}</span>
          <span class={['badge', { ok: item.phase === 'running', wait: item.phase === 'draft' }]}>
            {t(`campaigns.phase_${item.phase}`)}
          </span>
          <span class="muted">
            {t('campaigns.period')
              .replace('{start}', () => day(item.startDate))
              .replace('{end}', () => day(item.endDate))}
            · {t('campaigns.planned').replace('{count}', () => String(item.plannedAirings))}
          </span>
          {#if item.pendingSpots > 0}
            <span class="badge wait">
              {t('campaigns.pending_spots').replace('{count}', () => String(item.pendingSpots))}
            </span>
          {/if}
        </li>
      {/each}
    </ul>
  {/if}
</main>
