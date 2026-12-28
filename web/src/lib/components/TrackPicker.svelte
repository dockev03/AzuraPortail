<script lang="ts">
  import Music from '@lucide/svelte/icons/music';
  import { duration } from '#lib/audio.ts';
  import { t } from '#lib/i18n/index.ts';
  import { filtersFrom, library, type Track } from '#lib/library.ts';
  import type { Actions } from '#lib/sensitive.svelte.ts';

  interface Props {
    actions: Actions;
    onpick: (trackId: string, track: Track) => void;
    oncancel: () => void;
  }

  let { actions, onpick, oncancel }: Props = $props();
  let q = $state('');
  let found = $state.raw<Track[]>();

  const search = () =>
    actions.run(async () => {
      found = (await library({ ...filtersFrom(new URLSearchParams()), q })).items.slice(0, 20);
    });
</script>

<form
  class="row"
  onsubmit={(event) => {
    event.preventDefault();
    void search();
  }}
>
  <label>{t('clocks.search')} <input type="search" required bind:value={q} /></label>
  <button disabled={actions.busy}>{t('clocks.search_run')}</button>
  <button type="button" class="ghost" onclick={oncancel}>{t('common.cancel')}</button>
</form>
{#if found}
  <ul class="list-plain tracks">
    {#each found as track (track.id)}
      <li>
        <span class="note" aria-hidden="true"><Music size={18} strokeWidth={1.5} /></span>
        <span class="text">
          <strong>{track.title || t('clocks.untitled')}</strong>
          <span class="muted">{track.artist}</span>
        </span>
        <span class="muted time">{duration(track.lengthMs)}</span>
        <button
          type="button"
          class="ghost"
          disabled={actions.busy}
          onclick={() => onpick(track.id, track)}
        >
          {t('clocks.pick')}
        </button>
      </li>
    {:else}
      <li class="muted">{t('clocks.search_empty')}</li>
    {/each}
  </ul>
{/if}

<style>
  .tracks {
    gap: 0;
    max-height: 22rem;
    overflow-y: auto;
  }

  li {
    display: flex;
    align-items: center;
    gap: 0.75rem;
    padding: 0.5rem 0.25rem;
    border-bottom: 1px solid var(--surface-2);
    border-radius: var(--radius-block);
    transition: background-color 150ms ease;
  }

  li:hover {
    background: var(--surface-2);
  }

  .note {
    display: grid;
    flex: none;
    place-items: center;
    width: 40px;
    height: 40px;
    border-radius: 50%;
    background: var(--color-primary-soft);
    color: var(--color-accent-text);
  }

  .text {
    display: flex;
    flex: 1;
    flex-direction: column;
    min-width: 0;
  }

  .time {
    font-variant-numeric: tabular-nums;
  }
</style>
