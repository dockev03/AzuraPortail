<script lang="ts">
  import { untrack } from 'svelte';
  import type { Spot } from '#lib/api.ts';
  import type { SoundEdit } from '#lib/edits.ts';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import SoundVersions from '#lib/components/SoundVersions.svelte';
  import { t } from '#lib/i18n/index.ts';

  interface Props {
    campaignId: string;
    spot: Spot;
    canEdit: boolean;
    disabled: boolean;
    onsave: (change: Pick<Spot, 'weight' | 'validFrom' | 'validUntil'>) => void;
    onchoose: (versionId: string) => void;
    onedit: (edit: SoundEdit) => void;
    error?: string;
    /** Mention exigée par le secteur : à cocher avant de valider. */
    mention: string | null;
    onapprove: (versionId: string, mentionConfirmed: boolean) => void;
    onreject: (reason: string) => void;
    onremove: () => void;
  }

  let {
    campaignId,
    spot,
    canEdit,
    disabled,
    onsave,
    onchoose,
    onedit,
    error,
    mention,
    onapprove,
    onreject,
    onremove
  }: Props = $props();

  let weight = $state(untrack(() => spot.weight));
  let from = $state(untrack(() => spot.validFrom ?? ''));
  let until = $state(untrack(() => spot.validUntil ?? ''));
  let reason = $state('');
  let heard = $state(false);
</script>

<li class="card row">
  <strong>{spot.title}</strong>
  <span class={['badge', { ok: spot.status === 'approved', wait: spot.status === 'pending' }]}>
    {t(`spots.status_${spot.status}`)}
  </span>
  {#if spot.soundStatus === 'processing'}
    <span class="badge wait" role="status">{t('sounds.processing')}</span>
  {/if}

  {#if spot.rejectionReason}
    <Notice kind="error">{spot.rejectionReason}</Notice>
  {/if}

  {#if spot.soundStatus === 'ready'}
    <SoundVersions
      sound={{
        id: spot.soundId,
        title: spot.title,
        versionId: spot.versionId,
        versions: spot.versions,
        warnings: spot.warnings,
        canEdit,
        editStatus: spot.editStatus
      }}
      base="/api/campaigns/{campaignId}/spots/{spot.id}"
      {disabled}
      {onchoose}
      {onedit}
      {error}
    />
  {:else if spot.soundStatus === 'rejected'}
    <Notice kind="error">{t(`sounds.rejected_${spot.rejection ?? 'not_audio'}`)}</Notice>
  {/if}

  {#if canEdit}
    <form
      class="row"
      onsubmit={(event) => {
        event.preventDefault();
        onsave({ weight, validFrom: from || null, validUntil: until || null });
      }}
    >
      <label>
        {t('spots.weight')}
        <input type="number" required min="1" max="100" bind:value={weight} />
      </label>
      <label>{t('spots.from')} <input type="date" bind:value={from} /></label>
      <label>{t('spots.until')} <input type="date" min={from} bind:value={until} /></label>
      <button class="ghost" {disabled}>{t('common.save')}</button>
      <ConfirmButton
        label={t('spots.delete')}
        warning={t('spots.delete_confirm')}
        {disabled}
        onconfirm={onremove}
      />
    </form>
  {/if}

  {#if spot.canApprove && spot.soundStatus === 'ready' && spot.versionId}
    <form
      class="row"
      onsubmit={(event) => {
        event.preventDefault();
        onreject(reason);
      }}
    >
      {#if spot.status !== 'approved'}
        {#if mention}
          <label class="check">
            <input type="checkbox" bind:checked={heard} />
            {t('spots.mention_present').replace('{mention}', () => mention)}
          </label>
        {/if}
        <button
          type="button"
          disabled={disabled || (mention !== null && !heard)}
          onclick={() => onapprove(spot.versionId!, heard)}
        >
          {t('spots.approve')}
        </button>
      {/if}
      <label>{t('spots.reason')} <input required maxlength="500" bind:value={reason} /></label>
      <button class="danger" {disabled}>{t('spots.reject')}</button>
    </form>
  {/if}
</li>
