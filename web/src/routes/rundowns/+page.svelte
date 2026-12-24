<script lang="ts">
  import Printer from '@lucide/svelte/icons/printer';
  import { goto } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import RundownSheetView from '#lib/components/RundownSheetView.svelte';
  import { stationTime } from '#lib/date.ts';
  import { t } from '#lib/i18n/index.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();

  const keyOf = (date: string, block: string) => `${date}/${block}`;
  const asked = $derived(
    keyOf(page.url.searchParams.get('date') ?? '', page.url.searchParams.get('block') ?? '')
  );
  // Par défaut, le premier créneau qui n'est pas terminé.
  const selected = $derived(
    data.slots.find(({ slot }) => keyOf(slot.date, slot.blockKey) === asked) ??
      data.slots.find(({ slot }) => Date.parse(slot.end) > Date.now()) ??
      data.slots[0]
  );

  const choose = (value: string) => {
    const [date, block] = value.split('/');
    void goto(resolve(`/rundowns?date=${date}&block=${block}`));
  };
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('rundown.heading'))}</title>
</svelte:head>

<main>
  <PageHeader title={t('rundown.heading')} subtitle={t('rundown.help')}>
    {#if selected}
      <button type="button" class="ghost no-print" onclick={() => window.print()}>
        <Printer size={18} strokeWidth={1.5} aria-hidden="true" />
        {t('rundown.print')}
      </button>
    {/if}
  </PageHeader>

  <Messages {actions} />

  {#if selected}
    <label class="slot no-print">
      {t('rundown.slot')}
      <select
        value={keyOf(selected.slot.date, selected.slot.blockKey)}
        onchange={(event) => choose(event.currentTarget.value)}
      >
        {#each data.slots as { slot, show } (keyOf(slot.date, slot.blockKey))}
          <option value={keyOf(slot.date, slot.blockKey)}>
            {stationTime(slot.start)} · {show}{slot.prepared
              ? ` · ${t('rundown.prepared')}`
              : ''}{slot.orphan ? ` · ${t('rundown.orphan')}` : ''}
          </option>
        {/each}
      </select>
    </label>
    {#key keyOf(selected.slot.date, selected.slot.blockKey)}
      <RundownSheetView
        date={selected.slot.date}
        blockKey={selected.slot.blockKey}
        userId={data.session.userId}
        {actions}
      />
    {/key}
  {:else}
    <Empty text={t('rundown.none')} />
  {/if}
</main>

<style>
  .slot {
    max-width: 30rem;
    margin-block: var(--space);
  }
</style>
