<script lang="ts">
  import Inbox from '@lucide/svelte/icons/inbox';
  import type { Snippet } from 'svelte';

  let { text, children }: { text: string; children?: Snippet } = $props();
</script>

<div class="card empty">
  <Inbox size={32} strokeWidth={1.5} aria-hidden="true" />
  <p>{text}</p>
  {@render children?.()}
</div>
