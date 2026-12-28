<script lang="ts">
  import { cubicOut } from 'svelte/easing';
  import { prefersReducedMotion, Tween } from 'svelte/motion';

  let { value }: { value: number } = $props();

  // Compte depuis zéro au premier affichage seulement : ensuite la valeur est posée telle quelle.
  const shown = new Tween(0, { easing: cubicOut });
  let first = true;

  $effect(() => {
    void shown.set(value, { duration: first && !prefersReducedMotion.current ? 700 : 0 });
    first = false;
  });
</script>

<!-- Le lecteur d'écran lit la valeur finale, pas le décompte. -->
<span aria-hidden="true">{Math.round(shown.current)}</span>
<span class="said">{value}</span>

<style>
  .said {
    position: absolute;
    overflow: hidden;
    width: 1px;
    height: 1px;
    clip-path: inset(50%);
  }
</style>
