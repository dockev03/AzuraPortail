<script lang="ts">
  import { parseTime, preciseTime } from '#lib/edits.ts';
  import { t } from '#lib/i18n/index.ts';

  interface Props {
    label: string;
    value: number;
    onchange: (ms: number) => void;
  }

  let { label, value, onchange }: Props = $props();
  const steps = [-100, -10, 10, 100] as const;
</script>

<div class="row" role="group" aria-label={label}>
  <label>
    {label}
    <input
      inputmode="decimal"
      size="10"
      value={preciseTime(value)}
      onchange={(event) => {
        const ms = parseTime(event.currentTarget.value);
        if (ms !== undefined) onchange(ms);
        // Refusée ou rangée autrement : le champ redit toujours le point réel.
        event.currentTarget.value = preciseTime(value);
      }}
    />
  </label>
  {#each steps as step (step)}
    <button
      type="button"
      class="ghost"
      aria-label={t(step < 0 ? 'edit.earlier' : 'edit.later').replace('{seconds}', () =>
        (Math.abs(step) / 1000).toLocaleString('fr-FR')
      )}
      onclick={() => onchange(value + step)}
    >
      {step > 0 ? '+' : '−'}{(Math.abs(step) / 1000).toLocaleString('fr-FR')}
    </button>
  {/each}
</div>

<style>
  .row {
    align-items: flex-end;
  }

  button {
    min-width: 44px;
    min-height: 44px;
    padding-inline: 0.6em;
    font-variant-numeric: tabular-nums;
  }
</style>
