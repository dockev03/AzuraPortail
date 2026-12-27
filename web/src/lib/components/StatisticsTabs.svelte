<script lang="ts">
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import { t } from '#lib/i18n/index.ts';

  const tabs = [
    { path: '/statistics', label: 'history.tab_connected' },
    { path: '/statistics/history', label: 'history.tab' }
  ] as const;
</script>

<nav class="row" aria-label={t('statistics.heading')}>
  {#each tabs as tab (tab.path)}
    <a
      class="button ghost"
      href={resolve(tab.path)}
      aria-current={page.url.pathname === resolve(tab.path) ? 'page' : undefined}
    >
      {t(tab.label)}
    </a>
  {/each}
</nav>

<style>
  nav {
    margin-block: var(--space);
  }

  a[aria-current='page'] {
    background: var(--surface-1);
    font-weight: 600;
  }
</style>
