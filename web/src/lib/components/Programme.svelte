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
        <span class="name">{blockName(piece.slot, schedule.shows)}</span>
        {#if current}
          <!-- D'après la grille : ce n'est pas la preuve que cela passe. -->
          <span class="badge wait">{t('home.planned_now')}</span>
        {/if}
        <span class="badge">{t(`schedule.kind_${piece.slot.kind}`)}</span>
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
    max-height: 20rem;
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
    flex: 1;
  }

  .past {
    color: var(--text-muted);
  }
</style>
