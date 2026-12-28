<script lang="ts">
  import { resolve } from '$app/paths';
  import type { PublishedSchedule } from '#lib/api.ts';
  import { programmeOf, stationDate } from '#lib/home.ts';
  import { t } from '#lib/i18n/index.ts';
  import { blockName, clock, minutes } from '#lib/schedule.ts';

  let { schedule, timeZone }: { schedule: PublishedSchedule; timeZone: string | null } = $props();

  let now = $state.raw(new Date());
  $effect(() => {
    const timer = setInterval(() => (now = new Date()), 30_000);
    return () => clearInterval(timer);
  });

  const pieces = $derived(programmeOf(schedule, stationDate(now, timeZone)));
  const time = $derived(
    minutes(
      new Intl.DateTimeFormat('fr-FR', {
        hour: '2-digit',
        minute: '2-digit',
        timeZone: timeZone ?? undefined
      }).format(now)
    )
  );
</script>

<section class="card">
  <h2>{t('home.today')}</h2>
  <ul>
    {#each pieces as piece (`${piece.slot.key}|${piece.continued}`)}
      {const current = $derived(time >= piece.start && time < piece.end)}
      <li class={{ past: time >= piece.end }}>
        <strong>{clock(piece.start)}</strong>
        <span class={['initial', piece.slot.kind]} aria-hidden="true">
          {blockName(piece.slot, schedule.shows).slice(0, 1).toUpperCase()}
        </span>
        <span class="name">
          {blockName(piece.slot, schedule.shows)}
          <small class="muted">{t(`schedule.kind_${piece.slot.kind}`)}</small>
        </span>
        {#if current}
          <!-- D'après la grille : ce n'est pas la preuve que cela passe. -->
          <span class="badge wait">{t('home.planned_now')}</span>
        {:else}
          <span class="badge">{t(time >= piece.end ? 'home.past' : 'home.later')}</span>
        {/if}
      </li>
    {:else}
      <li class="muted">{t('home.today_empty')}</li>
    {/each}
  </ul>
  <a href={resolve('/schedule')}>{t('home.open_schedule')}</a>
</section>

<style>
  section {
    margin-block: 0;
  }

  ul {
    max-height: 32rem;
    padding: 0;
    overflow: auto;
    list-style: none;
  }

  li {
    display: flex;
    align-items: center;
    gap: 0.75rem;
    padding-block: 0.6rem;
    border-bottom: 1px solid var(--surface-2);
    font-variant-numeric: tabular-nums;
  }

  .name {
    display: flex;
    flex: 1;
    flex-direction: column;
  }

  .initial {
    display: grid;
    flex: none;
    place-items: center;
    width: 40px;
    height: 40px;
    border-radius: 50%;
    background: var(--color-primary-soft);
    font-weight: 600;
  }

  .initial.recorded {
    background: var(--surface-2);
  }

  .initial.music {
    background: color-mix(in srgb, var(--state-live) 16%, var(--surface-1));
  }

  .past {
    color: var(--text-muted);
  }
</style>
