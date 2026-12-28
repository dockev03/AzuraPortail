<script lang="ts">
  import { t } from '#lib/i18n/index.ts';
  import { weekdays } from '#lib/quota.ts';

  interface Props {
    /** Un bit par jour, lundi en premier. */
    days: number;
  }

  let { days = $bindable() }: Props = $props();
</script>

<fieldset class="row days">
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
  .days {
    border: none;
    padding: 0;
  }

  label {
    position: relative;
    justify-content: center;
    min-height: var(--control-height);
    padding-inline: 1rem;
    border: 1px solid var(--text-muted);
    border-radius: var(--radius-control);
    cursor: pointer;
    transition: background-color 150ms ease;
  }

  /* La case reste là pour le clavier et le lecteur d'écran : la pastille la montre. */
  input {
    position: absolute;
    opacity: 0;
    pointer-events: none;
  }

  label:has(input:checked) {
    border-color: var(--color-primary-strong);
    background: var(--color-primary-strong);
    color: var(--on-primary);
  }

  label:has(input:focus-visible) {
    outline: 2px solid var(--color-accent-text);
    outline-offset: 2px;
  }
</style>
