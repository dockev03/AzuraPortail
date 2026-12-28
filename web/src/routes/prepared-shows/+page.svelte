<script lang="ts">
  import { goto, invalidateAll } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { isTrouble, prepare, type PreparedSlot } from '#lib/prepared-shows.ts';
  import { shortDate } from '#lib/schedule.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();

  const create = (slot: PreparedSlot) =>
    actions.run(async () => {
      const { id } = await prepare(slot.date, slot.blockKey);
      await invalidateAll();
      await goto(resolve('/prepared-shows/[id]', { id }));
    });
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('prepared.heading'))}</title>
</svelte:head>

<main>
  <PageHeader title={t('prepared.heading')} subtitle={t('prepared.subtitle')} />
  <Messages {actions} />
  <p class="muted">{t('prepared.on_air_alone')}</p>

  {#if data.slots.length}
    <ul class="list-plain" aria-label={t('prepared.slots')}>
      {#each data.slots as slot (`${slot.date} ${slot.blockKey}`)}
        <li class="card entry">
          <strong>
            {shortDate(slot.date)} · {slot.start.slice(11, 16)} – {slot.end.slice(11, 16)}
          </strong>
          <span class="muted">{slot.show ?? t('prepared.no_show')} · {slot.clock}</span>
          {#if isTrouble(slot.state)}
            <Notice kind="warning">{t(`prepared.state_${slot.state!}`)}</Notice>
          {:else}
            <span>{t(slot.state ? `prepared.state_${slot.state}` : 'prepared.todo')}</span>
          {/if}
          {#if slot.slotChanged && slot.state !== 'hold_slot'}
            <Notice kind="warning">{t('prepared.slot_changed')}</Notice>
          {/if}
          {#if slot.id}
            <a class="button secondary" href={resolve('/prepared-shows/[id]', { id: slot.id })}>
              {t('prepared.open')}
            </a>
          {:else}
            <button type="button" disabled={actions.busy} onclick={() => void create(slot)}>
              {t('prepared.prepare')}
            </button>
          {/if}
        </li>
      {/each}
    </ul>
  {:else}
    <Empty text={t('prepared.empty')} />
  {/if}
</main>

<style>
  .entry {
    display: flex;
    flex-direction: column;
    align-items: flex-start;
    gap: 0.5rem;
  }
</style>
