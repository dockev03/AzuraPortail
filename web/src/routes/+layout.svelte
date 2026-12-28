<script lang="ts">
  import '@fontsource-variable/outfit';
  import '../app.css';
  import AppearanceSelect from '#lib/components/AppearanceSelect.svelte';
  import Brand from '#lib/components/Brand.svelte';
  import Shell from '#lib/components/Shell.svelte';

  let { data, children } = $props();
</script>

<svelte:head>
  {#if data.branding.icon}
    <link rel="icon" href={data.branding.icon} />
  {:else}
    <!-- Logo d'AzuraPortail, tant que la station n'a pas envoyé le sien. -->
    <link rel="icon" href="/favicon.svg" type="image/svg+xml" />
  {/if}
</svelte:head>

{#if data.shell}
  <Shell branding={data.branding} session={data.shell} unread={data.unread}>
    {@render children()}
  </Shell>
{:else}
  <header class="public">
    <Brand branding={data.branding} />
    <AppearanceSelect />
  </header>
  {@render children()}
{/if}

<style>
  .public {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: var(--space);
    padding: var(--space);
  }
</style>
