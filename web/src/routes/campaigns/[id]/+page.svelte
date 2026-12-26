<script lang="ts">
  import { goto, invalidateAll } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import {
    ApiError,
    approveCampaign,
    approveSpot,
    chooseSpotVersion,
    editSound,
    closeCampaign,
    deleteCampaign,
    deleteSpot,
    moveCampaign,
    rejectSpot,
    updateCampaign,
    updateSpot,
    withdrawAiring,
    type CampaignSheet
  } from '#lib/api.ts';
  import { day, sheetOf } from '#lib/campaigns.ts';
  import CampaignForm from '#lib/components/CampaignForm.svelte';
  import ClosureCard from '#lib/components/ClosureCard.svelte';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import PlacementCard from '#lib/components/PlacementCard.svelte';
  import ProofCard from '#lib/components/ProofCard.svelte';
  import SpotCard from '#lib/components/SpotCard.svelte';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';
  import { uploadSound } from '#lib/upload.ts';

  let { data } = $props();
  const actions = new Actions();
  const summary = $derived(data.campaign.summary);
  const id = $derived(data.campaign.summary.id);

  let percent = $state<number>();
  let failure = $state('');

  // Chaque action relit la fiche : la version et le statut affichés restent ceux du serveur.
  const act = (action: () => Promise<unknown>, done = '') =>
    actions.run(async () => {
      try {
        await action();
      } finally {
        await invalidateAll();
      }
    }, done);

  const save = (sheet: CampaignSheet) => act(() => updateCampaign(id, sheet), t('campaigns.saved'));

  const remove = () =>
    actions.run(async () => {
      await deleteCampaign(id);
      await goto(resolve('/campaigns'));
    });

  // Un envoi interrompu reprend en choisissant le même fichier.
  async function add(file: File | undefined) {
    if (!file) return;
    failure = '';
    percent = 0;
    try {
      await uploadSound({ campaignId: id }, file, {
        progress: (ratio) => (percent = Math.floor(ratio * 100))
      });
      await invalidateAll();
    } catch (cause) {
      failure = cause instanceof ApiError ? cause.message : errorMessage(undefined);
    }
    percent = undefined;
  }

  // La vérification et le placement se font en arrière-plan : on relit tant que ce n’est pas fini.
  $effect(() => {
    const waiting = data.campaign.spots.some(
      (spot) => spot.soundStatus === 'processing' || spot.editStatus === 'rendering'
    );
    if (!waiting && !data.campaign.placement?.isPending) return;
    const timer = setTimeout(() => void invalidateAll(), 3000);
    return () => clearTimeout(timer);
  });
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, summary.name)}</title>
</svelte:head>

<main>
  <PageHeader
    title={summary.name}
    subtitle={`${summary.advertiser} · ${t('campaigns.period')
      .replace('{start}', () => day(summary.startDate))
      .replace('{end}', () => day(summary.endDate))}`}
  >
    <a class="button ghost" href={resolve('/campaigns')}>{t('campaigns.back')}</a>
  </PageHeader>

  <Messages {actions} />

  <div class="card row">
    <span class={['badge', { ok: summary.phase === 'running', wait: summary.phase === 'draft' }]}>
      {t(`campaigns.phase_${summary.phase}`)}
    </span>
    <span>{t('campaigns.planned').replace('{count}', () => String(summary.plannedAirings))}</span>
    {#if data.campaign.canApprove}
      <button
        type="button"
        disabled={actions.busy}
        onclick={() => act(() => approveCampaign(id, data.campaign.revision))}
      >
        {t('campaigns.approve')}
      </button>
    {/if}
    {#if data.campaign.canEdit}
      {#if summary.phase === 'approved' || summary.phase === 'running'}
        <button
          type="button"
          class="ghost"
          disabled={actions.busy}
          onclick={() => act(() => moveCampaign(id, 'pause'))}
        >
          {t('campaigns.pause')}
        </button>
      {:else if summary.phase === 'paused'}
        <button
          type="button"
          class="ghost"
          disabled={actions.busy}
          onclick={() => act(() => moveCampaign(id, 'resume'))}
        >
          {t('campaigns.resume')}
        </button>
      {/if}
      {#if summary.phase !== 'ended'}
        <ConfirmButton
          label={t('campaigns.cancel')}
          warning={t('campaigns.cancel_confirm')}
          disabled={actions.busy}
          onconfirm={() => act(() => moveCampaign(id, 'cancel'))}
        />
      {/if}
      {#if summary.status === 'draft'}
        <ConfirmButton
          label={t('campaigns.delete')}
          warning={t('campaigns.delete_confirm')}
          disabled={actions.busy}
          onconfirm={remove}
        />
      {/if}
    {/if}
  </div>

  {#if data.campaign.canEdit}
    <Notice kind="warning">{t('campaigns.revalidate')}</Notice>
    {#key data.campaign.revision}
      <CampaignForm
        initial={sheetOf(data.campaign)}
        advertisers={data.advertisers}
        disabled={actions.busy}
        campaignId={id}
        onsave={save}
      />
    {/key}
  {:else}
    <ul class="list-plain">
      {#each data.campaign.windows as window, index (index)}
        <li class="card">
          {window.days.map((value) => t(`schedule.${value}`)).join(', ')} ·
          {window.start.slice(0, 5)} – {window.end.slice(0, 5)}
        </li>
      {/each}
    </ul>
    {#if data.campaign.capacity !== null && data.campaign.capacity < summary.plannedAirings}
      <Notice kind="warning">
        {t('campaigns.capacity_short').replace('{available}', () => String(data.campaign.capacity))}
      </Notice>
    {/if}
  {/if}

  {#if data.campaign.placement}
    <PlacementCard placement={data.campaign.placement} />
  {/if}

  {#if data.proof}
    <ProofCard campaignId={id} proof={data.proof} />
    <ClosureCard
      campaignId={id}
      proof={data.proof}
      disabled={actions.busy}
      onclose={() => act(() => closeCampaign(id), t('closure.done'))}
      onwithdraw={(airingId, reason) =>
        act(() => withdrawAiring(id, airingId, reason), t('closure.adjusted'))}
    />
  {/if}

  <h2>{t('spots.heading')}</h2>
  {#if summary.approvedSpots === 0}
    <Notice kind="warning">{t('campaigns.no_approved_spot')}</Notice>
  {/if}
  {#if data.campaign.canEdit}
    <div class="card">
      <label>
        {t('spots.add')}
        <input
          type="file"
          accept="audio/*,.mp3,.wav,.flac,.aac,.ogg"
          disabled={percent !== undefined}
          onchange={(event) => {
            void add(event.currentTarget.files?.[0]);
            event.currentTarget.value = '';
          }}
        />
        <small class="muted">{t('sounds.formats')}</small>
      </label>
      {#if percent !== undefined}
        <progress max="100" value={percent}></progress>
      {/if}
      {#if failure}
        <Notice kind="error">{failure}</Notice>
      {/if}
    </div>
  {/if}

  {#if data.campaign.spots.length === 0}
    <Empty text={t('spots.empty')} />
  {:else}
    <ul class="list-plain">
      {#each data.campaign.spots as spot (spot.id)}
        <SpotCard
          campaignId={id}
          {spot}
          canEdit={data.campaign.canEdit}
          disabled={actions.busy}
          onsave={(change) => act(() => updateSpot(id, spot.id, change), t('campaigns.saved'))}
          onchoose={(versionId) => act(() => chooseSpotVersion(id, spot.id, versionId))}
          onedit={(edit) => act(() => editSound(`/api/campaigns/${id}/spots/${spot.id}`, edit))}
          mention={data.campaign.mention}
          onapprove={(versionId, confirmed) =>
            act(() => approveSpot(id, spot.id, versionId, confirmed))}
          onreject={(reason) => act(() => rejectSpot(id, spot.id, reason))}
          onremove={() => act(() => deleteSpot(id, spot.id))}
        />
      {/each}
    </ul>
  {/if}
</main>
