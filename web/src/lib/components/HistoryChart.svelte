<script lang="ts">
  import {
    axisLabel,
    type Figures,
    fill,
    gaps,
    isPartial,
    measure,
    type Metric,
    moveTo,
    percent,
    type Period,
    periodLabel,
    rangeLabel,
    runs,
    type Span,
    ticks
  } from '#lib/history.ts';
  import { t } from '#lib/i18n/index.ts';
  import { figure } from '#lib/statistics.ts';

  interface Props {
    periods: Period[];
    span: Span;
    metric: Metric;
    selected: number;
    onselect: (index: number) => void;
    /** Quand le repère n'est pas l'année d'avant. Ses dates sont alors dites avec ses valeurs. */
    labels?: { now: string; before: string; gapsBefore: string };
  }

  let { periods, span, metric, selected, onselect, labels }: Props = $props();

  const beforeLabel = $derived(labels?.before ?? t('history.year_before'));
  const beforeName = (figures: Figures) =>
    labels ? `${beforeLabel}, ${periodLabel(span, figures)}` : beforeLabel;

  const id = $props.id();
  const height = 260;
  const area = { left: 48, right: 12, top: 24, bottom: 28 };
  const listed = 5;

  let width = $state(0);
  let hovered = $state<number>();

  const compared = $derived(periods.some((period) => period.yearBefore));
  const now = $derived(periods.map((period) => measure(period.figures.audience, metric)));
  const before = $derived(periods.map((period) => measure(period.yearBefore?.audience, metric)));
  const holes = $derived(gaps(periods.map((period) => period.figures)));
  const holesBefore = $derived(gaps(periods.map((period) => period.yearBefore)));
  const scale = $derived(ticks(Math.max(0, ...now.concat(before).map((v) => v ?? 0)), metric));

  const band = $derived(Math.max(0, width - area.left - area.right) / periods.length);
  const floor = height - area.bottom;
  const x = $derived((index: number) => area.left + (index + 0.5) * band);
  const y = $derived((value: number) => floor - (value / scale.at(-1)!) * (floor - area.top));
  // Une date sur « every », pour qu'elles ne se touchent pas.
  const every = $derived(Math.max(1, Math.ceil(72 / Math.max(band, 0.1))));
  const dense = $derived(band < 10);

  const path = (values: (number | null)[], run: number[]) =>
    run.map((index, rank) => `${rank ? 'L' : 'M'}${x(index)} ${y(values[index]!)}`).join('');

  const alone = (values: (number | null)[], index: number) =>
    (values[index - 1] ?? null) === null && (values[index + 1] ?? null) === null;

  /** Le chiffre et sa part confirmée, ou la cause du trou. */
  const say = (figures: Figures) => {
    const value = measure(figures.audience, metric);
    return value === null
      ? t(`history.cause_${figures.cause ?? 'no_record'}`)
      : fill('history.value', {
          value: figure(value, ''),
          metric: t(`history.metric_${metric}`).toLowerCase(),
          coverage: percent(figures.coverage) ?? t('statistics.unknown')
        });
  };
  const sentence = (period: Period) =>
    [
      `${periodLabel(span, period.figures)} : ${say(period.figures)}`,
      ...(period.yearBefore ? [`${beforeName(period.yearBefore)} : ${say(period.yearBefore)}`] : [])
    ].join('. ');

  const at = (event: MouseEvent) => {
    const box = (event.currentTarget as HTMLElement).getBoundingClientRect();
    const index = Math.floor((event.clientX - box.left - area.left) / band);
    return Math.min(Math.max(index, 0), periods.length - 1);
  };
</script>

{#snippet causes(title: string, list: typeof holes, numbered: boolean)}
  {#snippet item(hole: (typeof holes)[number], rank: number)}
    <li>
      {#if numbered}<span class="mark">{rank + 1}</span>{/if}
      {rangeLabel(hole.startsOn, hole.endsOn)} : {t(`history.cause_${hole.cause}`)}
    </li>
  {/snippet}
  {#if list.length > 0}
    <h3>{title}</h3>
    <ul>
      {#each list.slice(0, listed) as hole, rank (hole.first)}{@render item(hole, rank)}{/each}
    </ul>
    {#if list.length > listed}
      <details>
        <summary>
          {fill('history.more_gaps', { count: String(list.length - listed) })}
        </summary>
        <ul>
          {#each list.slice(listed) as hole, rank (hole.first)}
            {@render item(hole, rank + listed)}
          {/each}
        </ul>
      </details>
    {/if}
  {/if}
{/snippet}

<!-- Un curseur : les flèches passent d'une période à l'autre, et le lecteur d'écran lit chacune. -->
<div
  class="chart"
  role="slider"
  tabindex="0"
  aria-label={t('history.chart')}
  aria-describedby="{id}-keys"
  aria-valuemin={1}
  aria-valuemax={periods.length}
  aria-valuenow={selected + 1}
  aria-valuetext={sentence(periods[selected]!)}
  bind:clientWidth={width}
  onclick={(event) => onselect(at(event))}
  onpointermove={(event) => {
    if (event.pointerType === 'mouse') hovered = at(event);
  }}
  onpointerleave={() => (hovered = undefined)}
  onkeydown={(event) => {
    const target = moveTo(event.key, selected, periods.length);
    if (target === null || event.ctrlKey || event.altKey || event.metaKey) return;
    event.preventDefault();
    onselect(target);
  }}
>
  <svg {width} {height} aria-hidden="true">
    <defs>
      <pattern
        id="{id}-hatch"
        width="7"
        height="7"
        patternUnits="userSpaceOnUse"
        patternTransform="rotate(45)"
      >
        <line class="hatch" x1="0" y1="0" x2="0" y2="7" />
      </pattern>
    </defs>

    {#each scale as value (value)}
      <line class="rule" x1={area.left} x2={width - area.right} y1={y(value)} y2={y(value)} />
      <text class="tick" x={area.left - 8} y={y(value) + 4} text-anchor="end">
        {figure(value, '')}
      </text>
    {/each}
    {#each periods as period, index (period.figures.startsOn)}
      {#if index % every === 0 && x(index) < width - 24}
        <text class="tick" x={x(index)} y={height - 8} text-anchor="middle">
          {axisLabel(span, period.figures.startsOn)}
        </text>
      {/if}
    {/each}

    {#each holes as hole, rank (hole.first)}
      {const size = $derived((hole.last - hole.first + 1) * band)}
      <rect
        x={area.left + hole.first * band}
        y={area.top}
        width={size > 6 ? size - 2 : size}
        height={floor - area.top}
        fill="url(#{id}-hatch)"
      />
      {#if size >= 16}
        <text class="number" x={area.left + hole.first * band + size / 2} y={16}>{rank + 1}</text>
      {/if}
    {/each}

    <line class="cursor" x1={x(selected)} x2={x(selected)} y1={area.top} y2={floor} />
    {#if hovered !== undefined && hovered < periods.length}
      <line class="hover" x1={x(hovered)} x2={x(hovered)} y1={area.top} y2={floor} />
    {/if}

    {#each runs(before) as run (run[0])}<path class="before" d={path(before, run)} />{/each}
    {#each before as value, index (index)}
      {#if value !== null && (!dense || alone(before, index))}
        <rect class="square" x={x(index) - 2.5} y={y(value) - 2.5} width="5" height="5" />
      {/if}
    {/each}

    {#each runs(now) as run (run[0])}<path class="now" pathLength="1" d={path(now, run)} />{/each}
    {#each periods as period, index (period.figures.startsOn)}
      {const value = $derived(now[index] ?? null)}
      {const partial = $derived(isPartial(period.figures))}
      {#if value !== null && (!dense || partial || index === selected || alone(now, index))}
        <circle
          class={['dot', { partial }]}
          cx={x(index)}
          cy={y(value)}
          r={index === selected ? 6 : dense ? 2.5 : 4}
        />
      {/if}
    {/each}
  </svg>

  {#if hovered !== undefined && periods[hovered]}
    {const period = $derived(periods[hovered]!)}
    <div
      class="tip"
      aria-hidden="true"
      style:left="{Math.min(Math.max(x(hovered) - 120, 0), Math.max(0, width - 240))}px"
    >
      <strong>{periodLabel(span, period.figures)}</strong>
      <span>{say(period.figures)}</span>
      {#if period.yearBefore}
        <span>{beforeName(period.yearBefore)} : {say(period.yearBefore)}</span>
      {/if}
    </div>
  {/if}
</div>

<ul class="legend">
  <li>
    <svg width="28" height="12" aria-hidden="true">
      <path class="now" d="M0 6H28" /><circle class="dot" cx="14" cy="6" r="4" />
    </svg>
    {labels?.now ?? t('history.legend_now')}
  </li>
  {#if compared}
    <li>
      <svg width="28" height="12" aria-hidden="true">
        <path class="before" d="M0 6H28" />
        <rect class="square" x="11.5" y="3.5" width="5" height="5" />
      </svg>
      {beforeLabel}
    </li>
  {/if}
  {#if periods.some((period) => isPartial(period.figures))}
    <li>
      <svg width="12" height="12" aria-hidden="true">
        <circle class="dot partial" cx="6" cy="6" r="4" />
      </svg>
      {t('history.legend_partial')}
    </li>
  {/if}
  {#if holes.length > 0}
    <li>
      <svg width="20" height="12" aria-hidden="true">
        <rect width="20" height="12" fill="url(#{id}-hatch)" />
      </svg>
      {t('history.legend_gap')}
    </li>
  {/if}
</ul>
<p class="muted" id="{id}-keys">{t('history.keys')}</p>

{@render causes(t('history.gaps'), holes, true)}
{@render causes(labels?.gapsBefore ?? t('history.gaps_before'), holesBefore, false)}

<style>
  .chart {
    position: relative;
    min-height: 260px;
    border-radius: var(--radius-block);
    cursor: pointer;
    touch-action: pan-y;
  }

  .chart > svg {
    display: block;
    max-width: 100%;
  }

  .rule,
  .hatch {
    stroke: var(--text-muted);
    stroke-opacity: 0.25;
  }

  .hatch {
    stroke-width: 3;
    stroke-opacity: 0.35;
  }

  .tick,
  .number {
    fill: var(--text-muted);
    font-size: 0.75rem;
    font-variant-numeric: tabular-nums;
  }

  .number {
    fill: var(--text);
    font-weight: 600;
    text-anchor: middle;
  }

  .cursor,
  .hover {
    stroke: var(--text);
  }

  .hover {
    stroke: var(--text-muted);
    stroke-dasharray: 2 3;
  }

  .now,
  .before {
    fill: none;
    stroke: var(--color-accent-text);
    stroke-linejoin: round;
    stroke-width: 2;
  }

  .before {
    stroke: var(--text-muted);
    stroke-dasharray: 5 4;
  }

  .square {
    fill: var(--text-muted);
  }

  .dot {
    fill: var(--color-accent-text);
    stroke: var(--color-accent-text);
    stroke-width: 2;
  }

  .dot.partial {
    fill: var(--surface-1);
  }

  .tip {
    position: absolute;
    top: 0;
    display: grid;
    box-sizing: border-box;
    width: 240px;
    padding: 0.5rem 0.75rem;
    border: 1px solid var(--text-muted);
    border-radius: var(--radius-block);
    background: var(--surface-1);
    font-size: 0.85rem;
    pointer-events: none;
  }

  h3 {
    margin-bottom: 0;
    font-size: 1rem;
    font-weight: 500;
  }

  ul {
    margin-block: 0.5rem;
    padding: 0;
    list-style: none;
  }

  .legend {
    display: flex;
    flex-wrap: wrap;
    gap: 0.25rem 1.25rem;
  }

  .legend li {
    display: flex;
    align-items: center;
    gap: 0.5rem;
  }

  .mark {
    display: inline-block;
    min-width: 1.5em;
    font-weight: 600;
  }

  /* La courbe se dessine à l'affichage. */
  svg path.now[pathLength] {
    stroke-dasharray: 1;
    animation: draw-line 900ms ease-out backwards;
  }

  @keyframes draw-line {
    from {
      stroke-dashoffset: 1;
    }
  }
</style>
