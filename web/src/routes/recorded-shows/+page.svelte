<script lang="ts">
  import { goto } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { isTrouble } from '#lib/prepared-shows.ts';
  import { createRecording, type RecordedSlot } from '#lib/recordings.ts';
  import { shortDate } from '#lib/schedule.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();

  const create = (slot: RecordedSlot) =>
    actions.run(async () => {
      const { id } = await createRecording(slot.date, slot.blockKey);
      await goto(resolve('/recorded-shows/[id]', { id }));
    });
  const limit = (slot: RecordedSlot) =>
    t('recorded.frozen_at').replace(
      '{date}',
      () => `${shortDate(slot.frozenAt.slice(0, 10))}, ${slot.frozenAt.slice(11, 16)}`
    );
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('recorded.heading'))}</title>
</svelte:head>

<main>
  <PageHeader title={t('recorded.heading')} subtitle={t('recorded.subtitle')} />
  <Messages {actions} />

  {#if data.items.length}
    <ul class="list-plain" aria-label={t('recorded.slots')}>
      {#each data.items as slot (slot.recordingId ?? `${slot.date} ${slot.blockKey}`)}
        <li class="card entry">
          <strong>
            {shortDate(slot.date)} · {slot.start.slice(11, 16)} – {slot.end.slice(11, 16)}
          </strong>
          <span>{slot.show}{slot.title ? ` · ${slot.title}` : ''}</span>
          {#if slot.status === 'ready'}
            <span class="badge ok">{t('recorded.status_ready')}</span>
          {:else}
            <span class="badge wait">
              {t(slot.status ? `recorded.status_${slot.status}` : 'recorded.nothing')}
            </span>
          {/if}
          {#if slot.fromStudio}
            <span class="badge">{t('recorded.from_studio')}</span>
          {/if}
          {#if slot.slotGone}
            <Notice kind="warning">{t('recorded.slot_gone')}</Notice>
          {/if}
          {#if slot.state && slot.state !== 'waiting' && !(slot.slotGone && slot.state === 'hold_slot')}
            <Notice kind={isTrouble(slot.state) ? 'warning' : 'success'}>
              {t(`recorded.state_${slot.state}`)}
            </Notice>
          {/if}
          <span class="muted">{slot.frozen ? t('recorded.frozen') : limit(slot)}</span>
          {#if slot.recordingId}
            <a
              class="button secondary"
              href={resolve('/recorded-shows/[id]', { id: slot.recordingId })}
            >
              {t('recorded.open')}
            </a>
          {:else if slot.canWrite && !slot.frozen}
            <button type="button" disabled={actions.busy} onclick={() => void create(slot)}>
              {t('recorded.create')}
            </button>
          {/if}
        </li>
      {/each}
    </ul>
  {:else}
    <Empty text={t('recorded.empty')} />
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
