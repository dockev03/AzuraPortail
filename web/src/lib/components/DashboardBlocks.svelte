<script lang="ts">
  import CalendarPlus from '@lucide/svelte/icons/calendar-plus';
  import Headphones from '@lucide/svelte/icons/headphones';
  import Upload from '@lucide/svelte/icons/upload';
  import { resolve } from '$app/paths';
  import type { Dashboard } from '#lib/api.ts';
  import { t } from '#lib/i18n/index.ts';
  import { actionQuery, localTime } from '#lib/segments.ts';

  let { board }: { board: Dashboard } = $props();

  const kinds = {
    toApprove: { icon: Headphones, action: 'dashboard.listen', tone: 'soon' },
    toProvide: { icon: Upload, action: 'dashboard.provide', tone: 'primary' },
    emptySlots: { icon: CalendarPlus, action: 'dashboard.fill', tone: 'muted' }
  } as const;

  const blocks = $derived(
    (['toApprove', 'toProvide', 'emptySlots'] as const).flatMap((name) => {
      const lines = board[name];
      return lines ? [{ name, lines, ...kinds[name] }] : [];
    })
  );
</script>

{#if blocks.length > 0}
  <section class="card">
    <h2>{t('dashboard.todo')}</h2>
    {#each blocks as { name, lines, icon: Icon, action, tone } (name)}
      <div id={name}>
        <h3>{t(`dashboard.${name}`)}</h3>
        <ul class="list-plain">
          {#each lines as line (`${line.segmentId ?? line.slotId}|${line.date}`)}
            <li>
              <a href={resolve(`/segments${actionQuery(line)}`)}>
                <span class={['icon', tone]} aria-hidden="true">
                  <Icon size={18} strokeWidth={1.5} />
                </span>
                <span class="text">
                  <strong>{line.show}</strong>
                  <span class="muted">
                    {localTime(line.date, line.time)}{line.title ? ` · ${line.title}` : ''}
                  </span>
                </span>
                {#if line.status === 'rejected' || line.status === 'expired'}
                  <span class="badge wait">{t(`segments.state_${line.status}`)}</span>
                {/if}
                <span class="action">{t(action)}</span>
              </a>
            </li>
          {:else}
            <li class="muted">{t(`dashboard.${name}_empty`)}</li>
          {/each}
        </ul>
      </div>
    {/each}
  </section>
{/if}

<style>
  section {
    margin-block: 0;
  }

  h3 {
    margin-block: var(--space) 0.25rem;
    color: var(--text-muted);
    font-size: 0.9rem;
    font-weight: 600;
  }

  ul {
    gap: 0;
    margin: 0;
  }

  li {
    border-bottom: 1px solid var(--surface-2);
  }

  a {
    display: flex;
    align-items: center;
    gap: 0.75rem;
    padding: 0.6rem 0.25rem;
    border-radius: var(--radius-block);
    color: var(--text);
    text-decoration: none;
    transition: background-color 150ms ease;
  }

  a:hover {
    background: var(--surface-2);
  }

  .icon {
    display: grid;
    flex: none;
    place-items: center;
    width: 40px;
    height: 40px;
    border-radius: 50%;
    background: var(--color-primary-soft);
    color: var(--color-accent-text);
  }

  .icon.soon {
    background: color-mix(in srgb, var(--state-soon) 16%, var(--surface-1));
    color: var(--state-soon);
  }

  .icon.muted {
    background: var(--surface-2);
    color: var(--text-muted);
  }

  .text {
    display: flex;
    flex: 1;
    flex-direction: column;
    min-width: 0;
  }

  .action {
    padding: 0.2rem 0.9rem;
    border: 1px solid var(--surface-2);
    border-radius: 999px;
    color: var(--color-accent-text);
  }
</style>
