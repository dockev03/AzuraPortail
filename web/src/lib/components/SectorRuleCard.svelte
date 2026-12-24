<script lang="ts">
  import { untrack } from 'svelte';
  import type { ForbiddenWindow, SectorRule } from '#lib/api.ts';
  import Notice from '#lib/components/Notice.svelte';
  import { day } from '#lib/campaigns.ts';
  import { t } from '#lib/i18n/index.ts';
  import { WEEK } from '#lib/schedule.ts';

  interface Props {
    rule: SectorRule;
    canEdit: boolean;
    disabled: boolean;
    onsave: (change: { windows: ForbiddenWindow[]; mention: string | null }) => void;
    onconfirm: () => void;
  }

  let { rule, canEdit, disabled, onsave, onconfirm }: Props = $props();

  let windows = $state(
    untrack(() =>
      rule.windows.map(({ days, start, end }) => ({
        days: [...days],
        start: start.slice(0, 5),
        end: end.slice(0, 5)
      }))
    )
  );
  let mention = $state(untrack(() => rule.mention ?? ''));
  const valid = $derived(
    windows.every(
      ({ days, start, end }) =>
        days.length > 0 && start !== '' && end !== '' && (end === '00:00' || start < end)
    )
  );
</script>

<li class="card">
  <div class="row">
    <h2>{t(`sector.${rule.sector}`)}</h2>
    {#if rule.needsConfirmation}
      <span class="badge wait">{t('ad_rules.to_confirm')}</span>
    {:else if rule.confirmedAt}
      <span class="badge ok">
        {t('ad_rules.confirmed')
          .replace('{name}', () => rule.confirmedBy ?? '?')
          .replace('{date}', () => day(rule.confirmedAt!.slice(0, 10)))}
      </span>
    {/if}
  </div>

  {#if rule.needsConfirmation}
    <Notice kind="warning">{t('ad_rules.confirm_hint')}</Notice>
  {/if}

  {#if canEdit}
    <form
      onsubmit={(event) => {
        event.preventDefault();
        if (valid) onsave({ windows: $state.snapshot(windows), mention: mention.trim() || null });
      }}
    >
      {#each windows as window, index (index)}
        <fieldset>
          <legend>{t('ad_rules.forbidden')}</legend>
          <div class="row">
            {#each WEEK as value (value)}
              <label class="check">
                <input type="checkbox" {value} bind:group={window.days} />
                {t(`schedule.${value}`)}
              </label>
            {/each}
          </div>
          <div class="row">
            <label>{t('campaigns.from')} <input type="time" bind:value={window.start} /></label>
            <label>{t('campaigns.to')} <input type="time" bind:value={window.end} /></label>
            <button type="button" class="ghost" onclick={() => windows.splice(index, 1)}>
              {t('campaigns.remove_window')}
            </button>
          </div>
        </fieldset>
      {/each}
      <button
        type="button"
        class="ghost"
        onclick={() => windows.push({ days: [...WEEK], start: '00:00', end: '00:00' })}
      >
        {t('ad_rules.add_window')}
      </button>
      <label>{t('ad_rules.mention')} <input maxlength="300" bind:value={mention} /></label>
      <div class="row">
        <button disabled={disabled || !valid}>{t('common.save')}</button>
        {#if rule.needsConfirmation}
          <button type="button" class="ghost" {disabled} onclick={onconfirm}>
            {t('ad_rules.confirm')}
          </button>
        {/if}
      </div>
    </form>
  {:else}
    {#each rule.windows as window, index (index)}
      <p>
        {t('ad_rules.forbidden')} :
        {window.days.map((value) => t(`schedule.${value}`)).join(', ')} ·
        {window.start.slice(0, 5)} – {window.end.slice(0, 5)}
      </p>
    {:else}
      <p class="muted">{t('ad_rules.no_window')}</p>
    {/each}
    {#if rule.mention}
      <p>{t('ad_rules.mention')} : « {rule.mention} »</p>
    {/if}
  {/if}
</li>

<style>
  fieldset {
    margin: 0 0 0.75rem;
    padding: 0.75rem;
    border: 1px solid var(--text-muted);
    border-radius: var(--radius-block);
  }
</style>
