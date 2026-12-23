<script lang="ts">
  import type { Snippet } from 'svelte';

  interface Props {
    title: string;
    subtitle?: string;
    children?: Snippet;
  }

  let { title, subtitle, children }: Props = $props();
</script>

<div class="page-header">
  <div>
    <h1>{title}</h1>
    {#if subtitle}
      <p class="muted">{subtitle}</p>
    {/if}
  </div>
  {@render children?.()}
</div>
