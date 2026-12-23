<script lang="ts">
  import CircleAlert from '@lucide/svelte/icons/circle-alert';
  import CircleCheck from '@lucide/svelte/icons/circle-check';
  import TriangleAlert from '@lucide/svelte/icons/triangle-alert';
  import type { Snippet } from 'svelte';

  interface Props {
    kind: 'error' | 'success' | 'warning';
    children: Snippet;
  }

  let { kind, children }: Props = $props();
  const Icon = $derived(
    kind === 'error' ? CircleAlert : kind === 'warning' ? TriangleAlert : CircleCheck
  );
</script>

<!-- Un état porte toujours une icône et un texte, jamais la couleur seule. -->
<div class="notice {kind}" role={kind === 'error' ? 'alert' : 'status'}>
  <Icon size={20} strokeWidth={1.5} aria-hidden="true" />
  <div>{@render children()}</div>
</div>
