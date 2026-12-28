<script lang="ts">
  import type { AiringDay } from '#lib/api.ts';
  import { axisLabel, fill, moveTo, periodLabel, ticks } from '#lib/history.ts';
  import { airingTotal } from '#lib/home.ts';
  import { t } from '#lib/i18n/index.ts';

  interface Props {
    days: AiringDay[];
    sum: Omit<AiringDay, 'date'>;
    selected: number;
    onselect: (index: number) => void;
  }

  let { days, sum, selected, onselect }: Props = $props();

  const id = $props.id();
  const height = 220;
  const area = { left: 36, right: 4, top: 12, bottom: 28 };
  const series = ['aired', 'planned', 'missed'] as const;

  let width = $state(0);

  const scale = $derived(ticks(Math.max(0, ...days.map(airingTotal)), 'connections'));
  const band = $derived(Math.max(0, width - area.left - area.right) / days.length);
  const bar = $derived(Math.min(32, band * 0.7));
  const floor = height - area.bottom;
  const x = $derived((index: number) => area.left + (index + 0.5) * band);
  const y = $derived((value: number) => floor - (value / scale.at(-1)!) * (floor - area.top));
  const size = $derived((count: number) => (count / scale.at(-1)!) * (floor - area.top));
  /** Haut d'une tranche : les précédentes sont empilées dessous. */
  const top = $derived((day: AiringDay, rank: number) =>
    series.slice(0, rank + 1).reduce((from, name) => from - size(day[name]), floor)
  );

  const sentence = (day: AiringDay) =>
    fill('home.ads_day', {
      day: periodLabel('day', {
        startsOn: day.date,
        endsOn: day.date,
        cause: null,
        coverage: null,
        airSeconds: null,
        audience: null,
        bots: null
      }),
      aired: String(day.aired),
      planned: String(day.planned),
      missed: String(day.missed)
    });

  const at = (event: MouseEvent) => {
    const box = (event.currentTarget as HTMLElement).getBoundingClientRect();
    const index = Math.floor((event.clientX - box.left - area.left) / band);
    return Math.min(Math.max(index, 0), days.length - 1);
  };
</script>

<!-- Un curseur, comme la courbe d'audience : les flèches passent d'un jour à l'autre. -->
<div
  class="chart"
  role="slider"
  tabindex="0"
  aria-label={t('home.ads_chart')}
  aria-describedby="{id}-keys"
  aria-valuemin={1}
  aria-valuemax={days.length}
  aria-valuenow={selected + 1}
  aria-valuetext={sentence(days[selected]!)}
  bind:clientWidth={width}
  onclick={(event) => onselect(at(event))}
  onkeydown={(event) => {
    const target = moveTo(event.key, selected, days.length);
    if (target === null || event.ctrlKey || event.altKey || event.metaKey) return;
    event.preventDefault();
    onselect(target);
  }}
>
  <svg {width} {height} aria-hidden="true">
    <!-- Le motif distingue les manqués sans la couleur. -->
    <defs>
      <pattern
        id="{id}-missed"
        width="6"
        height="6"
        patternUnits="userSpaceOnUse"
        patternTransform="rotate(45)"
      >
        <rect class="ground" width="6" height="6" />
        <line class="stripe" x1="0" y1="0" x2="0" y2="6" />
      </pattern>
    </defs>

    {#each scale as value (value)}
      <line class="rule" x1={area.left} x2={width - area.right} y1={y(value)} y2={y(value)} />
      <text class="tick" x={area.left - 8} y={y(value) + 4} text-anchor="end">{value}</text>
    {/each}

    <rect
      class="cursor"
      x={x(selected) - band / 2}
      y={area.top}
      width={band}
      height={floor - area.top}
    />

    {#each days as day, index (day.date)}
      {#each series as name, rank (name)}
        {#if day[name] > 0}
          <rect
            class={name}
            x={x(index) - bar / 2}
            y={top(day, rank)}
            width={bar}
            height={size(day[name])}
            fill={name === 'missed' ? `url(#${id}-missed)` : undefined}
          />
        {/if}
      {/each}
      <text class="tick" x={x(index)} y={height - 8} text-anchor="middle">
        {axisLabel('day', day.date).slice(0, 5)}
      </text>
    {/each}
  </svg>
</div>

<ul class="legend">
  {#each series as name (name)}
    <li>
      <svg width="16" height="12" aria-hidden="true">
        <rect
          class={name}
          x="1"
          y="1"
          width="14"
          height="10"
          fill={name === 'missed' ? `url(#${id}-missed)` : undefined}
        />
      </svg>
      {t(`home.ads_${name}`)}
      <strong>{sum[name]}</strong>
    </li>
  {/each}
</ul>
<!-- Déjà lu par le curseur. -->
<p aria-hidden="true">{sentence(days[selected]!)}</p>
<p class="muted" id="{id}-keys">{t('home.ads_keys')}</p>

<style>
  .chart {
    min-height: 220px;
    border-radius: var(--radius-block);
    cursor: pointer;
  }

  .chart > svg {
    display: block;
    max-width: 100%;
  }

  .rule {
    stroke: var(--text-muted);
    stroke-opacity: 0.25;
  }

  .tick {
    fill: var(--text-muted);
    font-size: 0.75rem;
    font-variant-numeric: tabular-nums;
  }

  .cursor {
    fill: var(--text-muted);
    fill-opacity: 0.14;
  }

  .aired {
    fill: var(--color-accent-text);
  }

  .planned {
    fill: var(--surface-1);
    stroke: var(--text-muted);
    stroke-width: 2;
  }

  .ground {
    fill: var(--state-alert);
  }

  .stripe {
    stroke: var(--surface-1);
    stroke-width: 3;
  }

  ul {
    display: flex;
    flex-wrap: wrap;
    gap: 0.25rem 1.25rem;
    padding: 0;
    list-style: none;
  }

  li {
    display: flex;
    align-items: center;
    gap: 0.5rem;
  }

  /* Les barres montent à l'affichage. */
  .aired,
  .planned,
  .missed {
    transform-box: fill-box;
    transform-origin: bottom;
    animation: grow 700ms cubic-bezier(0.2, 1.2, 0.4, 1) backwards;
  }

  @keyframes grow {
    from {
      transform: scaleY(0);
    }
  }
</style>
