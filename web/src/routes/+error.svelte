<script lang="ts">
  import { errorMessage } from '#lib/i18n/index.ts';
  import { page } from '$app/state';
  import { pageTitle } from '#lib/title.ts';
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name)}</title>
</svelte:head>

<main>
  <p role="alert">{errorMessage(page.status === 404 ? 'not_found' : undefined)}</p>
</main>
