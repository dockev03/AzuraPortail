<script lang="ts">
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import { t } from '#lib/i18n/index.ts';

  const tabs = [
    { path: '/library', label: 'music.tracks' },
    { path: '/library/playlists', label: 'playlists.heading' },
    { path: '/library/clocks', label: 'clocks.heading' },
    { path: '/library/plan', label: 'clocks.plan' },
    { path: '/library/quota', label: 'quota.heading' }
  ] as const;
</script>

<nav class="row" aria-label={t('library.heading')}>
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
  a[aria-current='page'] {
    background: var(--surface-1);
    font-weight: 600;
  }
</style>
