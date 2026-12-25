<script lang="ts">
  /* eslint-disable svelte/no-navigation-without-resolve -- fichiers servis par l'API, pas des pages */
  import type { Proof } from '#lib/api.ts';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { airedAt, closureFileUrl } from '#lib/proof.ts';

  interface Props {
    campaignId: string;
    proof: Proof;
    disabled?: boolean;
    onclose: () => void;
    onwithdraw: (airingId: string, reason: string) => void;
  }

  let { campaignId, proof, disabled = false, onclose, onwithdraw }: Props = $props();

  let airingId = $state('');
  let reason = $state('');

  const when = (at: string | null) => airedAt({ at }) ?? t('proof.unknown');
</script>

{#if proof.closure || proof.canClose}
  <h2>{t('closure.heading')}</h2>
{/if}

{#if proof.canClose}
  <div class="card row">
    <ConfirmButton
      label={t('closure.close')}
      warning={t('closure.close_confirm')}
      {disabled}
      onconfirm={onclose}
    />
  </div>
{/if}

{#if proof.closure}
  <div class="card row">
    <span>{t('closure.closed_at').replace('{date}', () => when(proof.closure!.closedAt))}</span>
    <span>{t('closure.id')} <code>{proof.closure.id}</code></span>
    <a class="button ghost" href={closureFileUrl('json', campaignId)} download>
      {t('closure.json')}
    </a>
    <a class="button ghost" href={closureFileUrl('csv', campaignId)} download>{t('closure.csv')}</a>
  </div>

  <h3>{t('closure.adjustments')}</h3>
  {#if proof.closure.adjustments.length === 0}
    <p class="muted">{t('closure.none')}</p>
  {:else}
    <ul class="list-plain">
      {#each proof.closure.adjustments as adjustment (adjustment.number)}
        <li class="card">
          {adjustment.number}. {t(`closure.${adjustment.kind}`)} · {adjustment.spot} ·
          {when(adjustment.airing)}
          {#if adjustment.reason}
            · {adjustment.reason}
          {/if}
        </li>
      {/each}
    </ul>
  {/if}

  {#if proof.closure.canAdjust && proof.airings.length > 0}
    <form
      class="card row"
      onsubmit={(event) => {
        event.preventDefault();
        onwithdraw(airingId, reason);
        airingId = '';
        reason = '';
      }}
    >
      <label>
        {t('closure.airing')}
        <select required bind:value={airingId}>
          {#each proof.airings as airing (airing.id)}
            <option value={airing.id}>{when(airing.at)} · {airing.spot}</option>
          {/each}
        </select>
      </label>
      <label>{t('closure.reason')} <input required maxlength="500" bind:value={reason} /></label>
      <button class="danger" {disabled}>{t('closure.withdraw')}</button>
    </form>
  {/if}
{/if}
