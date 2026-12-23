<script lang="ts">
  import Notice from '#lib/components/Notice.svelte';
  import { errorMessage } from '#lib/i18n/index.ts';
  import { page } from '$app/state';
  import { pageTitle } from '#lib/title.ts';
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name)}</title>
</svelte:head>

<main>
  <Notice kind="error">{errorMessage(page.status === 404 ? 'not_found' : undefined)}</Notice>
</main>
