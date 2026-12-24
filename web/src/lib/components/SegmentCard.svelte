<script lang="ts">
  import Pencil from '@lucide/svelte/icons/pencil';
  import type { Segment } from '#lib/api.ts';
  import AlertStatus from '#lib/components/AlertStatus.svelte';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import SoundPlayer from '#lib/components/SoundPlayer.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { localTime, segmentState, stateClass } from '#lib/segments.ts';

  interface Props {
    segment: Segment;
    disabled: boolean;
    /** Présents dans la liste « À valider » seulement. */
    onapprove?: () => void;
    onreject?: (reason: string) => void;
    onedit?: () => void;
    onwithdraw?: () => void;
  }

  let { segment, disabled, onapprove, onreject, onedit, onwithdraw }: Props = $props();

  let reason = $state('');
  const shown = $derived(segmentState(segment));
</script>

<li class="card row" id="segment-{segment.id}">
  <strong>{localTime(segment.date, segment.time)}</strong>
  <span>{segment.title}</span>
  <span class={['badge', stateClass(shown)]}>{t(`segments.state_${shown}`)}</span>
  {#if segment.mode === 'strict'}
    <span class="badge">{t('segments.strict')}</span>
  {/if}
  <span class="muted">
    {t('segments.by')
      .replace('{author}', () => segment.author)
      .replace('{show}', () => segment.show)}
  </span>

  {#if segment.canEdit && !onapprove}
    <span class="end row">
      {#if onedit}
        <button type="button" class="ghost" onclick={onedit}>
          <Pencil size={16} strokeWidth={1.5} aria-hidden="true" />
          {t('common.edit')}
        </button>
      {/if}
      {#if onwithdraw}
        <ConfirmButton
          label={t('segments.withdraw')}
          warning={t('segments.withdraw_confirm')}
          {disabled}
          onconfirm={onwithdraw}
        />
      {/if}
    </span>
  {/if}

  {#if segment.alert}
    <span class="full row">
      <span>{t('alert.last_minute')}</span>
      <AlertStatus alert={segment.alert} />
    </span>
  {/if}
  {#if segment.rejectionReason && segment.status === 'rejected'}
    <span class="full">
      {t('segments.rejected_reason').replace('{reason}', () => segment.rejectionReason!)}
    </span>
  {/if}
  {#if segment.intro}
    <span class="full intro">{segment.intro}</span>
  {/if}

  {#if segment.versionId && segment.status !== 'withdrawn'}
    <SoundPlayer
      sound={{ id: segment.soundId, title: segment.title }}
      version={{ id: segment.versionId, peaks: segment.peaks, durationMs: segment.durationMs }}
    />
  {/if}

  {#if onapprove && onreject}
    <!-- Au clavier : Entrée dans le motif refuse, le bouton « Valider » est à part. -->
    <form
      class="row full"
      onsubmit={(event) => {
        event.preventDefault();
        onreject(reason);
      }}
    >
      <button type="button" {disabled} onclick={onapprove}>{t('segments.approve')}</button>
      <input
        required
        maxlength="500"
        aria-label={t('segments.reason')}
        placeholder={t('segments.reason')}
        bind:value={reason}
      />
      <button class="danger" {disabled}>{t('segments.reject')}</button>
    </form>
  {/if}
</li>

<style>
  .end {
    margin-inline-start: auto;
  }

  .full {
    flex: 1 1 100%;
  }

  .intro {
    white-space: pre-line;
  }

  input {
    flex: 1 1 12rem;
  }
</style>
