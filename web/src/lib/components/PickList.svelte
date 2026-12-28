<script lang="ts">
  import type { Snippet } from 'svelte';
  import { explain, needsAttention, type Pick } from '#lib/clocks.ts';
  import { stationTime } from '#lib/date.ts';
  import { t } from '#lib/i18n/index.ts';

  interface Props {
    picks: Pick[];
    /** Commandes d'un titre. Absentes : lecture seule. */
    controls?: Snippet<[Pick]>;
  }

  let { picks, controls }: Props = $props();
</script>

<ol class="list-plain picks">
  {#each picks as pick (pick.position)}
    <li class={{ reserve: pick.reserve }}>
      <div class="row">
        <span class="time">{pick.at.slice(11, 16)}</span>
        <strong>
          {pick.gap
            ? t('clocks.skipped')
            : [pick.artist, pick.title].filter(Boolean).join(' - ') || t('clocks.untitled')}
        </strong>
        {#if pick.category}<span class="muted">{pick.category}</span>{/if}
        {#if pick.reserve}<span class="badge">{t('clocks.reserve')}</span>{/if}
        {#if pick.pinned}<span class="badge ok">{t('clocks.pinned')}</span>{/if}
        {#if pick.status === 'aired' || pick.status === 'partial'}
          <span class="badge ok">{t(`clocks.status_${pick.status}`)}</span>
        {/if}
        {#if needsAttention(pick)}
          <span class="badge wait">{t('clocks.attention')}</span>
        {/if}
      </div>
      <p class="muted">{explain(pick, stationTime)}</p>
      {@render controls?.(pick)}
    </li>
  {/each}
</ol>

<style>
  .picks {
    gap: 0;
  }

  li {
    padding-block: 0.6rem;
    border-bottom: 1px solid var(--surface-2);
  }

  .time {
    min-width: 3rem;
    color: var(--text-muted);
    font-variant-numeric: tabular-nums;
  }

  p {
    margin: 0 0 0.75rem;
  }
</style>
