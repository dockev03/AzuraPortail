<script lang="ts">
  import { untrack } from 'svelte';
  import { campaignCapacity, type Advertiser, type CampaignSheet } from '#lib/api.ts';
  import { isValidSheet, newWindow } from '#lib/campaigns.ts';
  import Notice from '#lib/components/Notice.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { WEEK } from '#lib/schedule.ts';

  interface Props {
    initial: CampaignSheet;
    advertisers: Pick<Advertiser, 'id' | 'name'>[];
    disabled: boolean;
    /** Campagne existante : la capacité tient compte de la durée de ses spots. */
    campaignId?: string;
    onsave: (sheet: CampaignSheet) => void;
    oncancel?: () => void;
  }

  let { initial, advertisers, disabled, campaignId, onsave, oncancel }: Props = $props();

  let sheet = $state(untrack(() => structuredClone($state.snapshot(initial))));
  const valid = $derived(isValidSheet(sheet));
  let capacity = $state<number>();

  // Recalculée dès la saisie, après une courte pause. Le nom n'y change rien.
  $effect(() => {
    const draft = { ...$state.snapshot(sheet), name: '-' };
    capacity = undefined;
    if (!isValidSheet(draft)) return;
    let stale = false;
    const timer = setTimeout(() => {
      campaignCapacity(draft, campaignId).then(
        ({ available }) => {
          if (!stale) capacity = available;
        },
        () => {} // Simple avertissement : un échec ne bloque pas la saisie.
      );
    }, 400);
    return () => {
      stale = true;
      clearTimeout(timer);
    };
  });
</script>

<form
  class="card"
  onsubmit={(event) => {
    event.preventDefault();
    if (valid) onsave($state.snapshot(sheet));
  }}
>
  <div class="row">
    <label>
      {t('campaigns.advertiser')}
      <select bind:value={sheet.advertiserId}>
        {#each advertisers as advertiser (advertiser.id)}
          <option value={advertiser.id}>{advertiser.name}</option>
        {/each}
      </select>
    </label>
    <label>{t('campaigns.name')} <input required maxlength="200" bind:value={sheet.name} /></label>
    <label>
      {t('campaigns.external_ref')}
      <input
        maxlength="100"
        value={sheet.externalRef ?? ''}
        oninput={(event) => (sheet.externalRef = event.currentTarget.value || null)}
      />
    </label>
  </div>
  <div class="row">
    <label>
      {t('campaigns.start')} <input type="date" required bind:value={sheet.startDate} />
    </label>
    <label>
      {t('campaigns.end')}
      <input type="date" required min={sheet.startDate} bind:value={sheet.endDate} />
    </label>
    <label>
      {t('campaigns.airings')}
      <input type="number" required min="1" max="100000" bind:value={sheet.plannedAirings} />
    </label>
    <label>
      {t('campaigns.priority')}
      <input type="number" required min="1" max="5" bind:value={sheet.priority} />
    </label>
  </div>

  <h2>{t('campaigns.windows')}</h2>
  {#each sheet.windows as window, index (index)}
    <fieldset>
      <legend>{t('campaigns.days')}</legend>
      <div class="row">
        {#each WEEK as value (value)}
          <label class="check">
            <input type="checkbox" {value} bind:group={window.days} />
            {t(`schedule.${value}`)}
          </label>
        {/each}
      </div>
      <div class="row">
        <label>
          {t('campaigns.from')} <input type="time" required bind:value={window.start} />
        </label>
        <label>{t('campaigns.to')} <input type="time" required bind:value={window.end} /></label>
        <label>
          {t('campaigns.weight')}
          <input type="number" required min="1" max="100" bind:value={window.weight} />
        </label>
        {#if sheet.windows.length > 1}
          <button type="button" class="ghost" onclick={() => sheet.windows.splice(index, 1)}>
            {t('campaigns.remove_window')}
          </button>
        {/if}
      </div>
    </fieldset>
  {/each}
  <button type="button" class="ghost" onclick={() => sheet.windows.push(newWindow())}>
    {t('campaigns.add_window')}
  </button>

  {#if capacity !== undefined && capacity < sheet.plannedAirings}
    <Notice kind="warning">
      {t('campaigns.capacity_short').replace('{available}', () => String(capacity))}
    </Notice>
  {/if}

  <div class="row">
    <button disabled={disabled || !valid}>{t('common.save')}</button>
    {#if oncancel}
      <button type="button" class="ghost" onclick={oncancel}>{t('common.cancel')}</button>
    {/if}
  </div>
</form>

<style>
  fieldset {
    margin: 0 0 0.75rem;
    padding: 0.75rem;
    border: 1px solid var(--text-muted);
    border-radius: var(--radius-block);
  }
</style>
