<script lang="ts">
  import DaysField from '#lib/components/DaysField.svelte';
  import type { ForbiddenWindow } from '#lib/clocks.ts';
  import { t } from '#lib/i18n/index.ts';
  import { daysLabel } from '#lib/quota.ts';

  interface Props {
    windows: ForbiddenWindow[];
    canWrite: boolean;
    busy: boolean;
    onsave: (windows: ForbiddenWindow[]) => void;
  }

  let { windows, canWrite, busy, onsave }: Props = $props();
  let days = $state(127);
  let start = $state('06:00');
  let end = $state('22:00');
</script>

<section class="card">
  <h2>{t('clocks.forbidden')}</h2>
  <p class="muted">{t('clocks.forbidden_help')}</p>
  <ul class="list-plain">
    {#each windows as window, index (index)}
      <li class="row">
        <span>
          {daysLabel(window.days)} · {window.start.slice(0, 5)} – {window.end.slice(0, 5)}
        </span>
        {#if canWrite}
          <button
            type="button"
            class="ghost"
            disabled={busy}
            onclick={() => onsave(windows.filter((_, i) => i !== index))}
          >
            {t('clocks.forbidden_remove')}
          </button>
        {/if}
      </li>
    {:else}
      <li class="muted">{t('clocks.forbidden_none')}</li>
    {/each}
  </ul>
  {#if canWrite}
    <form
      class="row"
      onsubmit={(event) => {
        event.preventDefault();
        onsave([...windows, { days, start, end }]);
      }}
    >
      <DaysField bind:days />
      <label>{t('quota.start')} <input type="time" required bind:value={start} /></label>
      <label>{t('quota.end')} <input type="time" required bind:value={end} /></label>
      <button disabled={busy || days === 0}>{t('clocks.forbidden_add')}</button>
    </form>
  {/if}
</section>
