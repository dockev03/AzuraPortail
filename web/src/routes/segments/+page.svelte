<script lang="ts">
  import Plus from '@lucide/svelte/icons/plus';
  import { invalidateAll } from '$app/navigation';
  import { page } from '$app/state';
  import { untrack } from 'svelte';
  import { approveSegment, rejectSegment, withdrawSegment, type Segment } from '#lib/api.ts';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import SegmentCard from '#lib/components/SegmentCard.svelte';
  import SegmentForm from '#lib/components/SegmentForm.svelte';
  import SlotManager from '#lib/components/SlotManager.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { presetFrom, toApprove } from '#lib/segments.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();

  const active = $derived(data.shows.filter((show) => show.isActive));
  const targets = $derived(active.filter((show) => show.canDeposit));
  const waiting = $derived(toApprove(data.segments));

  /** `null` : nouveau passage. */
  let editing = $state<Segment | null>();

  // Venu du tableau de bord : le rendez-vous à remplir ou la chronique à traiter.
  const wanted = $derived(page.url.searchParams.get('segment'));
  let preset = $state(untrack(() => presetFrom(page.url.searchParams, data.slots)));
  if (untrack(() => preset)) editing = null;

  $effect(() => {
    if (wanted) document.getElementById(`segment-${wanted}`)?.scrollIntoView({ block: 'center' });
  });

  const close = () => {
    editing = undefined;
    preset = undefined;
  };

  const saved = async () => {
    close();
    await invalidateAll();
  };

  const act = (action: () => Promise<void>, done: string) =>
    actions.run(async () => {
      await action();
      await invalidateAll();
    }, done);

  // L'envoi se fait en arrière-plan : on relit tant qu'un passage l'attend.
  $effect(() => {
    if (!data.segments.some((s) => s.status === 'approved' && s.outcome === null)) return;
    const timer = setTimeout(() => void invalidateAll(), 5000);
    return () => clearTimeout(timer);
  });
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('segments.heading'))}</title>
</svelte:head>

<main>
  <PageHeader
    title={t('segments.heading')}
    subtitle={t('segments.summary').replace('{count}', () => String(data.segments.length))}
  >
    {#if targets.length > 0}
      <button
        type="button"
        onclick={() => {
          preset = undefined;
          editing = null;
        }}
      >
        <Plus size={18} strokeWidth={1.5} aria-hidden="true" />
        {t('segments.place')}
      </button>
    {/if}
  </PageHeader>

  <Messages {actions} />

  {#if editing !== undefined}
    {#key editing?.id}
      <SegmentForm
        shows={editing ? data.shows : targets}
        sounds={data.sounds}
        slots={data.slots}
        {preset}
        segment={editing ?? undefined}
        {actions}
        onsaved={() => void saved()}
        oncancel={close}
      />
    {/key}
  {/if}

  {#if waiting.length > 0}
    <h2>{t('segments.to_approve')}</h2>
    <ul class="list-plain">
      {#each waiting as segment (`${segment.id}|${segment.versionId}`)}
        <SegmentCard
          {segment}
          disabled={actions.busy}
          onapprove={() =>
            act(() => approveSegment(segment.id, segment.versionId!), t('segments.approved'))}
          onreject={(reason) =>
            act(() => rejectSegment(segment.id, reason), t('segments.rejected'))}
        />
      {/each}
    </ul>
    <h2>{t('segments.list')}</h2>
  {/if}

  {#if data.segments.length === 0}
    <Empty text={t('segments.empty')} />
  {:else}
    <ul class="list-plain">
      {#each data.segments as segment (segment.id)}
        <SegmentCard
          {segment}
          disabled={actions.busy}
          onedit={() => {
            editing = segment;
            scrollTo({ top: 0 });
          }}
          onwithdraw={segment.status === 'withdrawn'
            ? undefined
            : () => act(() => withdrawSegment(segment.id), t('segments.withdrawn'))}
        />
      {/each}
    </ul>
  {/if}

  {#if data.canManageSlots}
    <SlotManager
      shows={active}
      slots={data.slots}
      sounds={data.sounds}
      {actions}
      onchanged={() => invalidateAll()}
    />
  {/if}
</main>
