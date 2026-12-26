<script lang="ts">
  import { invalidateAll } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import {
    needsAttention,
    pinTrack,
    regenerate,
    releasePick,
    type PlannedHour
  } from '#lib/clocks.ts';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import MusicTabs from '#lib/components/MusicTabs.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import PickList from '#lib/components/PickList.svelte';
  import TrackPicker from '#lib/components/TrackPicker.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { status } from '#lib/quota.ts';
  import { shortDate } from '#lib/schedule.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();
  let replacing = $state<string>();
  const plan = $derived(data.plan);
  /** Tranches dont la prévision passe sous le seuil. */
  const low = $derived(
    data.quota.data.rows.filter(
      (row) => status(row.forecastShare, row.forecastHighShare, row.threshold) === 'below'
    )
  );

  const alerts = (hour: PlannedHour) => hour.picks.filter(needsAttention).length;

  const change = (action: () => Promise<void>) =>
    actions.run(async () => {
      await action();
      replacing = undefined;
      await invalidateAll();
    }, t('clocks.saved'));
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('clocks.plan'))}</title>
</svelte:head>

<main>
  <PageHeader title={t('clocks.plan')} subtitle={t('clocks.plan_subtitle')} />
  <MusicTabs />
  <Messages {actions} />

  {#if low.length > 0}
    <p class="notice warning" role="status">
      {t('clocks.quota_low').replace('{names}', () => low.map((row) => row.name).join(', '))}
      <a href={resolve('/library/quota')}>{t('quota.heading')}</a>
    </p>
  {/if}

  {#if plan.hours.length === 0}
    <Empty text={t('clocks.plan_empty')} />
  {:else}
    <p class="muted">{t('clocks.plan_help')}</p>
  {/if}

  {#each plan.hours as hour, index (hour.id)}
    <details class="card" open={index === 0}>
      <summary>
        <strong>
          {shortDate(hour.start.slice(0, 10))}
          {hour.start.slice(11, 16)} – {hour.end.slice(11, 16)}
        </strong>
        <span class="muted">
          {hour.clock} ·
          {t('clocks.titles').replace('{count}', () =>
            String(hour.picks.filter((pick) => pick.trackId && !pick.reserve).length)
          )}
        </span>
        {#if alerts(hour) > 0}
          <span class="badge wait">
            {t('clocks.alerts').replace('{count}', () => String(alerts(hour)))}
          </span>
        {/if}
      </summary>
      {#if plan.canWrite}
        {#if hour.canEdit}
          <button
            type="button"
            class="ghost"
            disabled={actions.busy}
            onclick={() => change(() => regenerate(hour.id))}
          >
            {t('clocks.regenerate')}
          </button>
        {:else}
          <p class="muted">{t('clocks.settled')}</p>
        {/if}
      {/if}
      <PickList picks={hour.picks}>
        {#snippet controls(pick)}
          {#if plan.canWrite && hour.canEdit && pick.id}
            {#if replacing === pick.id}
              <TrackPicker
                {actions}
                onpick={(trackId) => change(() => pinTrack(pick.id!, trackId))}
                oncancel={() => (replacing = undefined)}
              />
            {:else}
              <div class="row">
                <button
                  type="button"
                  class="ghost"
                  aria-label={`${t('clocks.replace')} ${pick.at.slice(11, 16)}`}
                  onclick={() => (replacing = pick.id!)}
                >
                  {t('clocks.replace')}
                </button>
                {#if pick.pinned}
                  <button
                    type="button"
                    class="ghost"
                    disabled={actions.busy}
                    onclick={() => change(() => releasePick(pick.id!))}
                  >
                    {t('clocks.release')}
                  </button>
                {/if}
              </div>
            {/if}
          {/if}
        {/snippet}
      </PickList>
    </details>
  {/each}
</main>

<style>
  summary {
    cursor: pointer;
  }
</style>
