<script lang="ts">
  import type { Branding } from '#lib/station.ts';

  let { branding, compact = false }: { branding: Branding; compact?: boolean } = $props();
</script>

<span class="brand">
  {#if compact && branding.icon}
    <img src={branding.icon} alt={branding.name} />
  {:else if compact}
    <span class="initial" aria-label={branding.name}>{branding.name.slice(0, 1)}</span>
  {:else}
    {#if branding.logoLight && branding.logoDark}
      <img class="logo-light" src={branding.logoLight} alt="" />
      <img class="logo-dark" src={branding.logoDark} alt="" />
    {:else if branding.logoLight || branding.logoDark}
      <img src={branding.logoLight ?? branding.logoDark} alt="" />
    {/if}
    <span>
      <strong>{branding.name}</strong>
      {#if branding.slogan}
        <small>{branding.slogan}</small>
      {/if}
    </span>
  {/if}
</span>

<style>
  .brand {
    display: inline-flex;
    align-items: center;
    gap: var(--space);
  }

  .brand > span:last-child:not(.initial) {
    display: flex;
    flex-direction: column;
  }

  img {
    max-height: 40px;
    max-width: 140px;
  }

  small {
    color: var(--text-muted);
  }

  .initial {
    display: grid;
    place-items: center;
    width: 40px;
    height: 40px;
    border-radius: 50%;
    background: var(--color-primary-strong);
    color: var(--on-primary);
    font-weight: 600;
  }
</style>
