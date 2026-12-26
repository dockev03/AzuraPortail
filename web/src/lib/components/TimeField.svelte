<script lang="ts">
  import { parseTime, preciseTime } from '#lib/edits.ts';
  import { t } from '#lib/i18n/index.ts';

  interface Props {
    label: string;
    /** Nul : pas encore saisi. */
    value: number | null;
    onchange: (ms: number) => void;
    /** Champ vidé. Sans elle, il reprend sa valeur. */
    onclear?: () => void;
  }

  let { label, value, onchange, onclear }: Props = $props();
  const text = $derived(value === null ? '' : preciseTime(value));
  const steps = [-100, -10, 10, 100] as const;
</script>

<div class="row" role="group" aria-label={label}>
  <label>
    {label}
    <input
      inputmode="decimal"
      size="10"
      value={text}
      onchange={(event) => {
        const typed = event.currentTarget.value;
        const ms = parseTime(typed);
        if (ms !== undefined) onchange(ms);
        else if (!typed.trim()) onclear?.();
        // Refusée ou rangée autrement : le champ redit toujours le point réel.
        event.currentTarget.value = text;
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
      disabled={value === null}
      onclick={() => onchange((value ?? 0) + step)}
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
