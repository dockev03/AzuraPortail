<script lang="ts">
  import type { PublishedSchedule } from '#lib/api.ts';
  import { KINDS, weekByDay, weekShares } from '#lib/home.ts';
  import { t } from '#lib/i18n/index.ts';
  import { DAY, durationText } from '#lib/schedule.ts';

  let { schedule }: { schedule: PublishedSchedule } = $props();

  const shares = $derived(weekShares(schedule));
  const days = $derived(weekByDay(schedule));
  const covered = $derived(Math.round(100 - shares[shares.length - 1].percent));

  const label = (kind: (typeof shares)[number]['kind']) =>
    kind === 'free' ? t('home.week_free') : t(`schedule.kind_${kind}`);

  const height = 120;
  /** Bas du segment d'un type : les précédents sont empilés dessous. */
  const below = (day: (typeof days)[number], rank: number) =>
    KINDS.slice(0, rank).reduce((sum, kind) => sum + day.minutes[kind], 0);
  const describe = (day: (typeof days)[number]) =>
    `${t(`schedule.${day.day}`)} : ${KINDS.map(
      (kind) => `${label(kind)} ${durationText(day.minutes[kind]) || '0'}`
    ).join(', ')}`;
</script>

<section class="card">
  <h2>{t('home.week')}</h2>
  <div class="share">
    <svg class="ring" viewBox="0 0 42 42" aria-hidden="true">
      {#each shares as share (share.kind)}
        <circle
          class={share.kind}
          cx="21"
          cy="21"
          r="15.9155"
          stroke-dasharray="{share.percent} {100 - share.percent}"
          stroke-dashoffset={25 - share.offset}
        />
      {/each}
      <text x="21" y="23">{covered} %</text>
    </svg>
    <ul>
      {#each shares as share (share.kind)}
        <li>
          <span class={['key', share.kind]} aria-hidden="true"></span>
          <span class="name">{label(share.kind)}</span>
          <strong>{durationText(share.minutes) || '0'}</strong>
        </li>
      {/each}
    </ul>
  </div>
  <div class="days">
    {#each days as day (day.day)}
      <figure>
        <svg viewBox="0 0 16 {height}" role="img" aria-label={describe(day)}>
          <rect class="free" width="16" {height} rx="3" />
          {#each KINDS as kind, rank (kind)}
            <rect
              class={kind}
              width="16"
              y={height - ((below(day, rank) + day.minutes[kind]) / DAY) * height}
              height={(day.minutes[kind] / DAY) * height}
            />
          {/each}
        </svg>
        <figcaption>{t(`schedule.${day.day}`).slice(0, 3)}</figcaption>
      </figure>
    {/each}
  </div>
</section>

<style>
  section {
    margin-block: 0;
  }

  .share {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: var(--space);
  }

  .ring {
    width: 10rem;
  }

  circle {
    fill: none;
    stroke-width: 6;
  }

  text {
    fill: var(--text);
    font-size: 7px;
    font-weight: 600;
    text-anchor: middle;
  }

  ul {
    flex: 1;
    min-width: 12rem;
    padding: 0;
    list-style: none;
  }

  li {
    display: flex;
    align-items: center;
    gap: 0.5rem;
    padding-block: 0.3rem;
  }

  .name {
    flex: 1;
  }

  .key {
    width: 0.8rem;
    height: 0.8rem;
    border-radius: 50%;
  }

  /* Mêmes teintes que la grille (ADR-28). */
  .live {
    background: var(--color-primary-strong);
    stroke: var(--color-primary-strong);
    fill: var(--color-primary-strong);
  }

  .recorded {
    background: var(--text-muted);
    stroke: var(--text-muted);
    fill: var(--text-muted);
  }

  .music {
    background: var(--state-live);
    stroke: var(--state-live);
    fill: var(--state-live);
  }

  .free {
    background: var(--surface-2);
    stroke: var(--surface-2);
    fill: var(--surface-2);
  }

  circle {
    fill: none;
  }

  /* La pastille « hors grille » est presque de la teinte de la carte : un contour la montre. */
  .key.free {
    box-shadow: inset 0 0 0 1px var(--text-muted);
  }

  .days {
    display: flex;
    justify-content: space-between;
    gap: 0.25rem;
  }

  figure {
    margin: 0;
    text-align: center;
  }

  figure svg {
    width: 1.25rem;
    height: 8rem;
  }

  figcaption {
    color: var(--text-muted);
    font-size: 0.8rem;
  }
</style>
