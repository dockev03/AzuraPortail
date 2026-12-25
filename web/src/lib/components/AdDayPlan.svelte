<script lang="ts">
  import { goto, invalidateAll } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { adCandidates, excludeSpot, placeSpot, type AdCandidate, type AdPlan } from '#lib/api.ts';
  import { day } from '#lib/campaigns.ts';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import { stationTime } from '#lib/on-air.ts';
  import { isAired, isWithdrawn, seconds } from '#lib/placement.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';

  let { plan, canEdit }: { plan: AdPlan; canEdit: boolean } = $props();
  const actions = new Actions();

  // Un seul écran ouvert à la fois : ses spots possibles sont lus à l’ouverture.
  let adding = $state<{ screenId: string; candidates: AdCandidate[]; spotId: string }>();

  const open = (screenId: string) =>
    actions.run(async () => {
      adding = { screenId, candidates: await adCandidates(screenId), spotId: '' };
    });

  const change = (action: () => Promise<unknown>) =>
    actions.run(async () => {
      try {
        await action();
        adding = undefined;
      } finally {
        await invalidateAll();
      }
    }, t('ad_plan.saved'));

  const show = (date: string) => {
    if (date) void goto(resolve(`/ad-breaks?date=${date}`), { reset: false });
  };
</script>

<h2>{t('ad_plan.heading')}</h2>
<div class="row">
  <label>
    {t('ad_plan.date')}
    <input type="date" value={plan.date} onchange={(event) => show(event.currentTarget.value)} />
  </label>
  <span class="muted">{t('ad_plan.until').replace('{date}', () => day(plan.until))}</span>
  {#if plan.isPending}
    <span class="badge wait" role="status">{t('placement.pending')}</span>
  {/if}
</div>

<Messages {actions} />

{#if plan.breaks.length === 0}
  <Empty text={t('ad_plan.empty')} />
{:else}
  <ul class="list-plain">
    {#each plan.breaks as screen (screen.id)}
      <li class="card">
        <div class="row">
          <strong>{stationTime(screen.dueAt)} · {screen.name}</strong>
          {#if screen.isFrozen}
            <span class="badge">{t('ad_plan.frozen')}</span>
          {/if}
          {#if isAired(screen)}
            <span class="muted">
              {t('ad_plan.filled')
                .replace('{filled}', () => String(seconds(screen.filledMs)))
                .replace('{max}', () => String(screen.maxSeconds))}
            </span>
          {:else}
            <span class="badge wait">{t('ad_plan.not_aired')}</span>
          {/if}
          {#if screen.issue}
            <span class="muted">{t(`ad_plan.issue_${screen.issue}`)}</span>
          {/if}
        </div>
        {#if screen.spots.length > 0}
          <ol>
            {#each screen.spots as spot (spot.campaignId)}
              <li class={{ withdrawn: isWithdrawn(spot) }}>
                <a href={resolve('/campaigns/[id]', { id: spot.campaignId })}>{spot.campaign}</a>
                · {spot.advertiser} · {spot.spot} · {seconds(spot.durationMs)} s
                {#if spot.isMakeGood}
                  <span class="badge">{t('ad_plan.make_good')}</span>
                {/if}
                {#if spot.isManual}
                  <span class="badge">{t('ad_plan.manual')}</span>
                {/if}
                {#if spot.status !== 'planned'}
                  <span
                    class={[
                      'badge',
                      { ok: spot.status === 'aired', wait: spot.status === 'missed' }
                    ]}
                  >
                    {t(`ad_plan.status_${spot.status}`)}
                  </span>
                {/if}
                {#if canEdit && !screen.isFrozen && spot.status === 'planned'}
                  <ConfirmButton
                    label={t('ad_plan.remove')}
                    warning={t('ad_plan.remove_confirm')}
                    disabled={actions.busy}
                    onconfirm={() => change(() => excludeSpot(screen.id, spot.campaignId))}
                  />
                {/if}
              </li>
            {/each}
          </ol>
        {/if}
        {#if canEdit && !screen.isFrozen}
          {#if adding?.screenId !== screen.id}
            <button
              type="button"
              class="ghost"
              disabled={actions.busy}
              onclick={() => open(screen.id)}
            >
              {t('ad_plan.add')}
            </button>
          {:else}
            <form
              class="row"
              onsubmit={(event) => {
                event.preventDefault();
                const { spotId } = adding!;
                void change(() => placeSpot(screen.id, spotId));
              }}
            >
              {#if adding.candidates.length === 0}
                <span class="muted">{t('ad_plan.no_candidate')}</span>
              {:else}
                <label>
                  {t('ad_plan.spot')}
                  <select required bind:value={adding.spotId}>
                    {#each adding.candidates as candidate (candidate.spotId)}
                      <option value={candidate.spotId} disabled={candidate.reason !== null}>
                        {candidate.campaign} · {candidate.advertiser} · {candidate.spot}
                        · {seconds(candidate.durationMs)} s
                        {candidate.reason
                          ? ` (${errorMessage(`placement_${candidate.reason}`)})`
                          : ''}
                      </option>
                    {/each}
                  </select>
                </label>
                <button disabled={actions.busy || !adding.spotId}>{t('ad_plan.place')}</button>
              {/if}
              <button type="button" class="ghost" onclick={() => (adding = undefined)}>
                {t('common.cancel')}
              </button>
            </form>
          {/if}
        {/if}
      </li>
    {/each}
  </ul>
{/if}

<style>
  ol {
    margin: 0.5rem 0 0;
  }

  .withdrawn {
    color: var(--text-muted);
  }
</style>
