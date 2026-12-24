<script lang="ts">
  import Pencil from '@lucide/svelte/icons/pencil';
  import Plus from '@lucide/svelte/icons/plus';
  import { invalidateAll } from '$app/navigation';
  import { page } from '$app/state';
  import {
    deleteAdvertiser,
    saveAdvertiser,
    type AdSector,
    type Advertiser,
    type AdvertiserSheet
  } from '#lib/api.ts';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();
  const sectors: AdSector[] = ['other', 'alcohol', 'credit', 'gambling', 'automotive', 'health'];

  let form = $state<AdvertiserSheet & { id: string | null }>();

  const edit = (advertiser?: Advertiser) =>
    (form = {
      id: advertiser?.id ?? null,
      name: advertiser?.name ?? '',
      sector: advertiser?.sector ?? 'other',
      contact: advertiser?.contact ?? '',
      externalRef: advertiser?.externalRef ?? ''
    });

  const save = () =>
    actions.run(async () => {
      const { id, ...sheet } = form!;
      await saveAdvertiser(id, sheet);
      form = undefined;
      await invalidateAll();
    }, t('advertisers.saved'));

  const remove = (id: string) =>
    actions.run(async () => {
      await deleteAdvertiser(id);
      await invalidateAll();
    });
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('advertisers.heading'))}</title>
</svelte:head>

<main>
  <PageHeader
    title={t('advertisers.heading')}
    subtitle={t('advertisers.summary').replace('{count}', () => String(data.advertisers.length))}
  >
    {#if data.canWrite}
      <button type="button" onclick={() => edit()}>
        <Plus size={18} strokeWidth={1.5} aria-hidden="true" />
        {t('advertisers.add')}
      </button>
    {/if}
  </PageHeader>

  <Messages {actions} />

  {#if form}
    <form
      class="card"
      onsubmit={(event) => {
        event.preventDefault();
        void save();
      }}
    >
      <h2>{t(form.id ? 'advertisers.edit' : 'advertisers.add')}</h2>
      <div class="row">
        <label>
          {t('advertisers.name')} <input required maxlength="200" bind:value={form.name} />
        </label>
        <label>
          {t('advertisers.sector')}
          <select bind:value={form.sector}>
            {#each sectors as sector (sector)}
              <option value={sector}>{t(`sector.${sector}`)}</option>
            {/each}
          </select>
        </label>
        <label>
          {t('advertisers.external_ref')}
          <input maxlength="100" bind:value={form.externalRef} />
        </label>
      </div>
      <label>
        {t('advertisers.contact')}
        <textarea maxlength="500" rows="2" bind:value={form.contact}></textarea>
      </label>
      <div class="row">
        <button disabled={actions.busy}>{t('common.save')}</button>
        <button type="button" class="ghost" onclick={() => (form = undefined)}>
          {t('common.cancel')}
        </button>
      </div>
    </form>
  {/if}

  {#if data.advertisers.length === 0}
    <Empty text={t('advertisers.empty')} />
  {:else}
    <ul class="list-plain">
      {#each data.advertisers as advertiser (advertiser.id)}
        <li class="card row">
          <strong>{advertiser.name}</strong>
          <span class="badge">{t(`sector.${advertiser.sector}`)}</span>
          <span class="muted">
            {t('advertisers.campaigns').replace('{count}', () => String(advertiser.campaigns))}
          </span>
          {#if data.canWrite}
            <button type="button" class="ghost" onclick={() => edit(advertiser)}>
              <Pencil size={16} strokeWidth={1.5} aria-hidden="true" />
              {t('common.edit')}
            </button>
            {#if advertiser.campaigns === 0}
              <ConfirmButton
                label={t('advertisers.delete')}
                warning={t('advertisers.delete_confirm')}
                disabled={actions.busy}
                onconfirm={() => remove(advertiser.id)}
              />
            {/if}
          {/if}
        </li>
      {/each}
    </ul>
  {/if}
</main>
