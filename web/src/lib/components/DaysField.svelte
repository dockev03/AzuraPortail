<script lang="ts">
  import { t } from '#lib/i18n/index.ts';
  import { weekdays } from '#lib/quota.ts';

  interface Props {
    /** Un bit par jour, lundi en premier. */
    days: number;
  }

  let { days = $bindable() }: Props = $props();
</script>

<fieldset class="row chips">
  <legend>{t('slots.days')}</legend>
  {#each weekdays as key, index (key)}
    <label>
      <input
        type="checkbox"
        checked={(days & (1 << index)) !== 0}
        onchange={() => (days ^= 1 << index)}
      />
      {t(key)}
    </label>
  {/each}
</fieldset>

<style>
  fieldset {
    padding: 0;
    border: none;
  }
</style>
