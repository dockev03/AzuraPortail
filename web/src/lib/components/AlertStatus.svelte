<script lang="ts">
  import type { StudioAlert } from '#lib/api.ts';
  import { t } from '#lib/i18n/index.ts';

  let { alert }: { alert: StudioAlert } = $props();
</script>

<span class="badge">{t(`alert.change_${alert.change}`)}</span>
{#if alert.tooLate}
  <span class="badge wait">{t('alert.too_late')}</span>
{:else}
  <span class={['badge', alert.appliedH24 ? 'ok' : 'wait']}>
    {t(alert.appliedH24 ? 'alert.h24_applied' : 'alert.h24_pending')}
  </span>
  <span class={['badge', alert.appliedStudio ? 'ok' : 'wait']}>
    {t(alert.appliedStudio ? 'alert.studio_applied' : 'alert.studio_pending')}
  </span>
  <span class="muted">{t(alert.seen ? 'alert.seen' : 'alert.unseen')}</span>
{/if}
