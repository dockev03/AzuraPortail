<script lang="ts">
  import TriangleAlert from '@lucide/svelte/icons/triangle-alert';
  import type { ScheduleSlot, Slot, Weekday } from '#lib/api.ts';
  import { t } from '#lib/i18n/index.ts';
  import {
    blockName,
    clock,
    DAY,
    endOf,
    minutes,
    moved,
    piecesOf,
    resized,
    snap,
    DRAG_STEP,
    STEP,
    WEEK
  } from '#lib/schedule.ts';

  interface Props {
    slots: ScheduleSlot[];
    names: Record<string, string>;
    /** Rendez-vous des chroniques, en repère. */
    appointments: Slot[];
    conflicts?: Set<string>;
    /** Absents : grille en lecture seule. */
    onchange?: (slot: ScheduleSlot) => void;
    onedit?: (slot: ScheduleSlot) => void;
    oncreate?: (day: Weekday, time: string) => void;
    onremove?: (slot: ScheduleSlot) => void;
  }

  let {
    slots,
    names,
    appointments,
    conflicts = new Set(),
    onchange,
    onedit,
    oncreate,
    onremove
  }: Props = $props();

  /** Colonne montrée sur petit écran. */
  let shown = $state<Weekday>(WEEK[(new Date().getDay() + 6) % 7]);

  interface Drag {
    slot: ScheduleSlot;
    resize: boolean;
    x: number;
    y: number;
    columnWidth: number;
    dayHeight: number;
    next: ScheduleSlot;
  }

  let drag = $state.raw<Drag>();
  /** Un glissement se termine par un clic, qui ne doit pas ouvrir le formulaire. */
  let dragged = false;

  const visible = $derived(
    drag ? slots.map((slot) => (slot.key === drag!.slot.key ? drag!.next : slot)) : slots
  );
  const percent = (minute: number) => `${(minute / DAY) * 100}%`;
  const label = (slot: ScheduleSlot) =>
    t('schedule.slot_label')
      .replace('{day}', () => t(`schedule.${slot.day}`))
      .replace('{start}', () => slot.time.slice(0, 5))
      .replace('{end}', () => endOf(slot))
      .replace('{name}', () => blockName(slot, names))
      .replace('{kind}', () => t(`schedule.kind_${slot.kind}`)) +
    (conflicts.has(slot.key) ? `, ${t('schedule.conflict')}` : '');

  function start(event: PointerEvent, slot: ScheduleSlot, resize: boolean) {
    // Au doigt, le geste fait défiler la page : un appui ouvre le formulaire.
    if (!onchange || event.button !== 0 || event.pointerType === 'touch') return;
    const column = (event.currentTarget as HTMLElement).closest('.column')!.getBoundingClientRect();
    drag = {
      slot,
      resize,
      x: event.clientX,
      y: event.clientY,
      columnWidth: column.width,
      dayHeight: column.height,
      next: slot
    };
    event.stopPropagation();
  }

  function move(event: PointerEvent) {
    if (!drag) return;
    const delta = snap(((event.clientY - drag.y) / drag.dayHeight) * DAY);
    const days = Math.round((event.clientX - drag.x) / drag.columnWidth);
    if (!dragged && delta === 0 && days === 0) return;
    if (!dragged) {
      // Pas avant : la capture prendrait aussi le clic simple, qui ouvre le formulaire.
      (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
      dragged = true;
    }
    drag = {
      ...drag,
      next: drag.resize ? resized(drag.slot, delta) : moved(drag.slot, days, delta)
    };
  }

  function drop() {
    if (!drag) return;
    const { slot, next } = drag;
    drag = undefined;
    if (
      next.day !== slot.day ||
      minutes(next.time) !== minutes(slot.time) ||
      next.durationMinutes !== slot.durationMinutes
    )
      onchange?.(next);
  }

  function key(event: KeyboardEvent, slot: ScheduleSlot) {
    if (event.key === 'Escape') drag = undefined;
    if (!onchange) return;
    const step = event.shiftKey ? STEP : DRAG_STEP;
    const next =
      event.key === 'ArrowUp'
        ? moved(slot, 0, -step)
        : event.key === 'ArrowDown'
          ? moved(slot, 0, step)
          : event.key === 'ArrowLeft'
            ? moved(slot, -1, 0)
            : event.key === 'ArrowRight'
              ? moved(slot, 1, 0)
              : undefined;
    if (next) {
      event.preventDefault();
      onchange(next);
      shown = next.day;
      // Le bloc change de colonne : il garde le focus.
      requestAnimationFrame(() => document.getElementById(`slot-${slot.key}`)?.focus());
    } else if (event.key === 'Delete') {
      event.preventDefault();
      onremove?.(slot);
    }
  }

  /** La grille s'ouvre à 6 h : la nuit reste au-dessus, à portée de défilement. */
  function morning(element: HTMLElement) {
    element.scrollTop = (element.querySelector('.hours')!.clientHeight / 24) * 6 - 8;
  }

  function create(event: MouseEvent, day: Weekday) {
    if (!oncreate || event.target !== event.currentTarget || dragged) return;
    const box = (event.currentTarget as HTMLElement).getBoundingClientRect();
    const minute = ((event.clientY - box.top) / box.height) * DAY;
    oncreate(day, clock(Math.floor(minute / 30) * 30));
  }
</script>

<div class="days filters" role="group" aria-label={t('schedule.day')}>
  {#each WEEK as day (day)}
    <button type="button" aria-pressed={shown === day} onclick={() => (shown = day)}>
      {t(`slots.${day}`)}
    </button>
  {/each}
</div>

<div class="scroller" {@attach morning}>
  <!-- svelte-ignore a11y_no_static_element_interactions -->
  <div
    class={['week', drag && 'dragging']}
    onpointerdowncapture={() => (dragged = false)}
    onpointermove={move}
    onpointerup={drop}
    onpointercancel={() => (drag = undefined)}
  >
    <div aria-hidden="true">
      <div class="corner"></div>
      <div class="hours">
        {#each { length: 24 }, hour (hour)}
          <span style:top={percent(hour * 60)}>{clock(hour * 60)}</span>
        {/each}
      </div>
    </div>
    {#each WEEK as day (day)}
      <section class={['day', shown === day && 'shown']} aria-label={t(`schedule.${day}`)}>
        <h3>{t(`schedule.${day}`)}</h3>
        <!-- Le bouton « Ajouter un créneau » fait la même chose au clavier. -->
        <!-- svelte-ignore a11y_click_events_have_key_events -->
        <div class={['column', oncreate && 'editable']} onclick={(event) => create(event, day)}>
          {#each piecesOf(visible, day) as { slot, start: from, end, continued } (`${slot.key}|${continued}`)}
            {const conflict = $derived(conflicts.has(slot.key))}
            <button
              type="button"
              id={continued ? undefined : `slot-${slot.key}`}
              class={['block', slot.kind, { conflict, short: end - from < 45 }]}
              style:top={percent(from)}
              style:height={percent(end - from)}
              tabindex={continued ? -1 : 0}
              aria-label={label(slot)}
              title={label(slot)}
              aria-disabled={!onedit}
              onpointerdown={(event) => start(event, slot, false)}
              onkeydown={(event) => key(event, slot)}
              onclick={() => {
                if (!dragged) onedit?.(slot);
              }}
            >
              <span class="name">
                {#if conflict}<TriangleAlert size={14} strokeWidth={2} aria-hidden="true" />{/if}
                {blockName(slot, names)}
              </span>
              <span class="time">
                {slot.time.slice(0, 5)}-{endOf(slot)} · {t(`schedule.kind_${slot.kind}`)}
              </span>
              {#if onchange && end === from + slot.durationMinutes - (continued ? DAY : 0)}
                <span
                  class="handle"
                  aria-hidden="true"
                  onpointerdown={(event) => start(event, slot, true)}
                ></span>
              {/if}
            </button>
          {/each}
          {#each appointments.filter((a) => a.days.includes(day)) as appointment (appointment.id)}
            <span
              class="appointment"
              style:top={percent(minutes(appointment.time))}
              title={t('schedule.appointment')
                .replace('{name}', () => names[appointment.showId] ?? '')
                .replace('{time}', () => appointment.time.slice(0, 5))}
            ></span>
          {/each}
        </div>
      </section>
    {/each}
  </div>
</div>

<ul class="legend row">
  {#each ['live', 'recorded', 'music'] as const as kind (kind)}
    <li class="row"><span class="swatch {kind}"></span>{t(`schedule.kind_${kind}`)}</li>
  {/each}
  <li class="row"><span class="swatch hole"></span>{t('schedule.legend_gap')}</li>
  {#if appointments.length > 0}
    <li class="row"><span class="swatch-line"></span>{t('schedule.legend_appointment')}</li>
  {/if}
</ul>

<style>
  .week {
    --hour: 2.6rem;
    --head: 2rem;
    display: grid;
    grid-template-columns: 3rem repeat(7, minmax(0, 1fr));
    font-variant-numeric: tabular-nums;
  }

  .week.dragging {
    cursor: grabbing;
    user-select: none;
  }

  .days {
    display: none;
  }

  .scroller {
    max-height: max(28rem, 70vh);
    overflow: hidden auto;
    border-radius: var(--radius-block);
  }

  .hours {
    position: relative;
    height: calc(24 * var(--hour));
    color: var(--text-muted);
    font-size: 0.75rem;
  }

  /* Cache les heures qui défilent au-dessus des noms des jours. */
  .corner {
    position: sticky;
    top: 0;
    z-index: 3;
    height: var(--head);
    background: var(--surface-1);
  }

  .hours span {
    position: absolute;
    transform: translateY(-50%);
  }

  .day {
    margin: 0;
  }

  h3 {
    position: sticky;
    top: 0;
    z-index: 3;
    height: var(--head);
    margin: 0;
    background: var(--surface-1);
    font-size: 0.9rem;
    font-weight: 600;
    text-align: center;
  }

  /* Le fond hachuré est un trou : les créneaux le couvrent. */
  .column,
  .swatch.hole {
    background: repeating-linear-gradient(
      135deg,
      var(--surface-1) 0 7px,
      color-mix(in srgb, var(--text-muted) 12%, var(--surface-1)) 7px 14px
    );
  }

  .column {
    position: relative;
    height: calc(24 * var(--hour));
    overflow: hidden;
    border: 1px solid var(--surface-2);
  }

  .column.editable {
    cursor: copy;
  }

  .block {
    position: absolute;
    inset-inline: 1px;
    display: flex;
    flex-direction: column;
    align-items: flex-start;
    justify-content: flex-start;
    gap: 0;
    min-height: 0;
    padding: 2px 6px;
    overflow: hidden;
    border: 1px solid var(--surface-1);
    border-inline-start: 4px solid;
    border-radius: var(--radius-block);
    color: var(--text);
    font-size: 0.8rem;
    line-height: 1.25;
    text-align: start;
    animation: appear 280ms ease-out backwards;
    transition:
      box-shadow 180ms ease,
      filter 180ms ease;
  }

  /* Pas de déplacement au survol : le bloc ne doit pas fuir le pointeur qui le saisit. */
  .block:not(:disabled):hover,
  .block:not(:disabled):active {
    z-index: 2;
    transform: none;
    box-shadow: 0 8px 18px color-mix(in srgb, var(--color-secondary) 24%, transparent);
    filter: saturate(1.2);
  }

  @keyframes appear {
    from {
      opacity: 0;
      transform: scale(0.94);
    }
  }

  .block[aria-disabled='true'] {
    cursor: default;
  }

  .block:focus-visible {
    z-index: 2;
    outline-offset: -2px;
  }

  .block.short {
    flex-direction: row;
    gap: 0.4em;
    padding-block: 0;
    line-height: 1.1;
  }

  .live {
    border-inline-start-color: var(--color-primary-strong);
    background: var(--color-primary-soft);
  }

  .recorded {
    border-inline-start-color: var(--color-secondary);
    background: color-mix(in srgb, var(--text-muted) 28%, var(--surface-1));
  }

  .music {
    border-inline-start-color: var(--state-live);
    background: color-mix(in srgb, var(--state-live) 16%, var(--surface-1));
  }

  .block.conflict {
    z-index: 1;
    outline: 2px solid var(--state-alert);
    outline-offset: -2px;
  }

  /* Le second est décalé : le créneau qu'il recouvre reste lisible. */
  .block.conflict ~ .block.conflict {
    inset-inline-start: 18%;
  }

  .block.conflict .name {
    color: var(--state-alert);
  }

  .name {
    font-weight: 600;
  }

  .name :global(svg) {
    vertical-align: -2px;
  }

  .time {
    color: var(--text-muted);
    white-space: nowrap;
  }

  .handle {
    position: absolute;
    inset-inline: 0;
    bottom: 0;
    height: min(8px, 40%);
    cursor: ns-resize;
  }

  .appointment {
    position: absolute;
    z-index: 1;
    inset-inline-end: 0;
    width: 0.9rem;
    height: 3px;
    background: var(--text);
  }

  .legend {
    gap: 1rem;
    margin-bottom: 0;
    padding: 0;
    list-style: none;
    font-size: 0.85rem;
  }

  .swatch {
    width: 1.1rem;
    height: 1.1rem;
    border: 0 solid var(--text-muted);
    border-inline-start-width: 4px;
    border-radius: 4px;
  }

  .swatch-line {
    width: 0.9rem;
    height: 3px;
    background: var(--text);
  }

  @media (max-width: 48rem) {
    .days {
      display: flex;
      flex-wrap: wrap;
    }

    .week {
      grid-template-columns: 3rem minmax(0, 1fr);
    }

    .day:not(.shown) {
      display: none;
    }
  }
</style>
