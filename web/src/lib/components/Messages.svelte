<script lang="ts">
  import Notice from '#lib/components/Notice.svelte';
  import type { Actions } from '#lib/sensitive.svelte.ts';

  let { actions }: { actions: Actions } = $props();
</script>

{#if actions.error}
  <Notice kind="error">{actions.error}</Notice>
{/if}
{#if actions.status}
  <Notice kind="success">{actions.status}</Notice>
{/if}
