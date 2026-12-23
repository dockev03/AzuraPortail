<script lang="ts">
  import { page } from '$app/state';
  import { errorMessage, t } from '#lib/i18n/index.ts';
</script>

<svelte:head>
  <title>{t('app.title')}</title>
</svelte:head>

<main>
  <p role="alert">{errorMessage(page.status === 404 ? 'not_found' : undefined)}</p>
</main>
