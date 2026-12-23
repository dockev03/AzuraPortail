<script lang="ts">
  import { t } from '#lib/i18n/index.ts';

  interface Props {
    label: string;
    warning: string;
    disabled?: boolean;
    onconfirm: () => void;
  }

  let { label, warning, disabled = false, onconfirm }: Props = $props();
  let asked = $state(false);
</script>

{#if asked}
  <span class="row" role="group" aria-label={label}>
    <span>{warning}</span>
    <button
      type="button"
      class="danger"
      {disabled}
      onclick={() => {
        asked = false;
        onconfirm();
      }}
    >
      {t('common.confirm')}
    </button>
    <button type="button" class="ghost" onclick={() => (asked = false)}>
      {t('common.cancel')}
    </button>
  </span>
{:else}
  <button type="button" class="ghost" {disabled} onclick={() => (asked = true)}>{label}</button>
{/if}
