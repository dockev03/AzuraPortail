<script lang="ts">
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
  <ul class="list-plain">
    {#each found as track (track.id)}
      <li class="row">
        <span>{[track.artist, track.title].filter(Boolean).join(' - ')}</span>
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
