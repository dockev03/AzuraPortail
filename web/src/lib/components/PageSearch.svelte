<script lang="ts">
  import Search from '@lucide/svelte/icons/search';
  import { goto } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { t } from '#lib/i18n/index.ts';
  import { type NavItem, route, searchPages } from '#lib/nav.ts';

  let { items }: { items: NavItem[] } = $props();

  let dialog = $state<HTMLDialogElement>();
  let query = $state('');
  const results = $derived(searchPages(items, query));

  function open() {
    query = '';
    dialog?.showModal();
  }

  function shortcut(event: KeyboardEvent) {
    if (!(event.ctrlKey || event.metaKey) || event.key.toLowerCase() !== 'k') return;
    event.preventDefault();
    if (!dialog?.open) open();
  }

  /** Entrée : la première page trouvée. */
  async function first(event: SubmitEvent) {
    event.preventDefault();
    if (results.length === 0) return;
    dialog?.close();
    await goto(resolve(route(results[0].path)));
  }
</script>

<svelte:window onkeydown={shortcut} />

<button type="button" class="ghost trigger" aria-keyshortcuts="Control+K Meta+K" onclick={open}>
  <Search size={20} strokeWidth={1.5} aria-hidden="true" />
  <span class="text">{t('search.open')}</span>
  <kbd aria-hidden="true">Ctrl K</kbd>
</button>

<dialog bind:this={dialog} aria-label={t('search.open')}>
  <form onsubmit={first}>
    <label>
      {t('search.label')}
      <!-- svelte-ignore a11y_autofocus -->
      <input type="search" autofocus autocomplete="off" bind:value={query} />
    </label>
  </form>
  <ul class="list-plain">
    {#each results as item (item.path)}
      <li>
        <a href={resolve(route(item.path))} onclick={() => dialog?.close()}>{t(item.label)}</a>
      </li>
    {:else}
      <li class="muted" role="status">{t('search.empty')}</li>
    {/each}
  </ul>
  <button type="button" class="ghost" onclick={() => dialog?.close()}>{t('search.close')}</button>
</dialog>

<style>
  .trigger {
    background: var(--surface-1);
    border-color: transparent;
    color: var(--text-muted);
  }

  kbd {
    padding: 0 0.4em;
    border-radius: var(--radius-block);
    background: var(--surface-2);
    font: inherit;
    font-size: 0.8rem;
  }

  dialog {
    box-sizing: border-box;
    width: min(32rem, calc(100vw - 2 * var(--space)));
    max-height: 70vh;
    margin-block-start: 10vh;
    padding: var(--space);
    border: none;
    border-radius: var(--radius-card);
    background: var(--surface-1);
    color: var(--text);
  }

  dialog::backdrop {
    background: color-mix(in srgb, var(--text) 45%, transparent);
  }

  dialog a {
    display: flex;
    align-items: center;
    min-height: 44px;
    color: var(--text);
    text-decoration: none;
  }

  ul {
    gap: 0;
  }

  @media (max-width: 48rem) {
    .text,
    kbd {
      display: none;
    }
  }
</style>
