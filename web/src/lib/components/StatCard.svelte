<script lang="ts">
  import type { Component } from 'svelte';
  import Count from '#lib/components/Count.svelte';

  interface Props {
    label: string;
    value: number;
    hint: string;
    href: string;
    icon: Component<{ size?: number; strokeWidth?: number }>;
    tone?: 'primary' | 'soon' | 'muted';
  }

  let { label, value, hint, href, icon: Icon, tone = 'primary' }: Props = $props();
</script>

<!-- L'adresse est déjà résolue par la page : c'est le plus souvent une ancre. -->
<!-- eslint-disable-next-line svelte/no-navigation-without-resolve -->
<a class="card stat" {href}>
  <span class="title">{label}</span>
  <span class={['icon', tone]} aria-hidden="true"><Icon size={28} strokeWidth={1.5} /></span>
  <span class="figure"><Count {value} /></span>
  <span class="muted">{hint}</span>
</a>

<style>
  .stat {
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 0.5rem;
    margin: 0;
    text-align: center;
  }

  .title {
    align-self: flex-start;
    font-weight: 600;
  }

  .icon {
    display: grid;
    place-items: center;
    width: 4rem;
    height: 4rem;
    border-radius: var(--radius-card);
    background: var(--color-primary-soft);
    color: var(--color-accent-text);
    transition: transform 250ms cubic-bezier(0.2, 1.6, 0.4, 1);
  }

  .soon {
    background: color-mix(in srgb, var(--state-soon) 16%, var(--surface-1));
    color: var(--state-soon);
  }

  .muted.icon,
  .icon.muted {
    background: var(--surface-2);
    color: var(--text-muted);
  }

  .stat:hover .icon {
    transform: scale(1.12) rotate(-6deg);
  }
</style>
