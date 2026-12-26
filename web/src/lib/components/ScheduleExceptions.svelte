<script lang="ts">
  import type { ScheduleException, ScheduleKind, ScheduleSlot, Show } from '#lib/api.ts';
  import type { Clock } from '#lib/clocks.ts';
  import BlockFields from '#lib/components/BlockFields.svelte';
  import { t } from '#lib/i18n/index.ts';
  import {
    describeBlock,
    describeException,
    durationBetween,
    endOf,
    isOnStep,
    minutes,
    shortDate,
    weekdayOf
  } from '#lib/schedule.ts';

  interface Props {
    exceptions: ScheduleException[];
    slots: ScheduleSlot[];
    names: Record<string, string>;
    shows?: Show[];
    clocks?: Clock[];
    /** Absent : liste en lecture seule. */
    onchange?: (exceptions: ScheduleException[]) => void;
  }

  let { exceptions, slots, names, shows = [], clocks = [], onchange }: Props = $props();

  /** Clé de l'exception ouverte. Nouvelle si elle n'est pas dans la liste. */
  let editing = $state<string>();
  let date = $state('');
  let action = $state<ScheduleException['action']>('replace');
  let slotKey = $state('');
  let start = $state('');
  let end = $state('');
  let kind = $state<ScheduleKind>('live');
  let showId = $state('');
  let clockId = $state('');

  const isNew = $derived(!exceptions.some((e) => e.key === editing));
  // Un créneau n'a qu'une exception par date.
  const targets = $derived(
    date === ''
      ? []
      : slots
          .filter(
            (slot) =>
              slot.day === weekdayOf(date) &&
              !exceptions.some(
                (e) => e.key !== editing && e.date === date && e.slotKey === slot.key
              )
          )
          .sort((a, b) => minutes(a.time) - minutes(b.time))
  );
  const target = $derived(targets.find((slot) => slot.key === slotKey));
  const valid = $derived(
    date !== '' &&
      (action === 'add' || target !== undefined) &&
      (action === 'cancel' ||
        (isOnStep(start) && isOnStep(end) && (kind === 'music' || showId !== '')))
  );

  function open(exception?: ScheduleException) {
    editing = exception?.key ?? crypto.randomUUID();
    date = exception?.date ?? '';
    action = exception?.action ?? 'replace';
    slotKey = exception?.slotKey ?? '';
    start = exception?.time?.slice(0, 5) ?? '';
    end =
      exception?.time && exception.durationMinutes
        ? endOf({ time: exception.time, durationMinutes: exception.durationMinutes })
        : '';
    kind = exception?.kind ?? 'live';
    showId = exception?.showId ?? '';
    clockId = exception?.clockId ?? '';
  }

  /** Un remplacement part de l'horaire du créneau visé. */
  function choose(key: string) {
    slotKey = key;
    const slot = slots.find((s) => s.key === key);
    if (!slot || action !== 'replace') return;
    start = slot.time.slice(0, 5);
    end = endOf(slot);
    kind = slot.kind;
    showId = slot.showId ?? '';
    clockId = slot.clockId ?? '';
  }

  function save() {
    const cancelled = action === 'cancel';
    const saved: ScheduleException = {
      key: editing!,
      date,
      action,
      slotKey: action === 'add' ? null : slotKey,
      time: cancelled ? null : start,
      durationMinutes: cancelled ? null : durationBetween(start, end),
      kind: cancelled ? null : kind,
      showId: cancelled ? null : showId || null,
      clockId: (!cancelled && kind === 'music' && clockId) || null
    };
    onchange?.(
      [...exceptions.filter((e) => e.key !== saved.key), saved].sort((a, b) =>
        a.date.localeCompare(b.date)
      )
    );
    editing = undefined;
  }
</script>

<section class="card">
  <div class="row head">
    <h2>{t('schedule.exceptions')}</h2>
    {#if onchange && editing === undefined}
      <button type="button" class="ghost" onclick={() => open()}>
        {t('schedule.exception_add')}
      </button>
    {/if}
  </div>

  {#if editing !== undefined}
    <form
      onsubmit={(event) => {
        event.preventDefault();
        if (valid) save();
      }}
    >
      <h3>{t(isNew ? 'schedule.exception_add' : 'schedule.exception_edit')}</h3>
      <div class="row">
        <label>
          {t('schedule.date')}
          <input type="date" required bind:value={date} />
        </label>
        <label>
          {t('schedule.action')}
          <select bind:value={action}>
            {#each ['replace', 'cancel', 'add'] as const as value (value)}
              <option {value}>{t(`schedule.action_${value}`)}</option>
            {/each}
          </select>
        </label>
        {#if action !== 'add'}
          <label>
            {t('schedule.target')}
            <select
              value={target ? slotKey : ''}
              required
              onchange={(event) => choose(event.currentTarget.value)}
            >
              <option value="">
                {date && targets.length === 0 ? t('schedule.no_target') : ''}
              </option>
              {#each targets as slot (slot.key)}
                <option value={slot.key}>{describeBlock(slot, names)}</option>
              {/each}
            </select>
          </label>
        {/if}
      </div>
      {#if action !== 'cancel'}
        <BlockFields {shows} {clocks} bind:start bind:end bind:kind bind:showId bind:clockId />
      {/if}
      <div class="row">
        <button disabled={!valid}>{t('common.save')}</button>
        <button type="button" class="ghost" onclick={() => (editing = undefined)}>
          {t('common.cancel')}
        </button>
      </div>
    </form>
  {/if}

  <ul class="list-plain">
    {#each exceptions as exception (exception.key)}
      <li class="row">
        <strong>{shortDate(exception.date)}</strong>
        <span>{describeException(exception, slots, names)}</span>
        {#if onchange}
          <button type="button" class="ghost" onclick={() => open(exception)}>
            {t('common.edit')}
          </button>
          <button
            type="button"
            class="ghost"
            onclick={() => onchange(exceptions.filter((e) => e.key !== exception.key))}
          >
            {t('schedule.remove')}
          </button>
        {/if}
      </li>
    {:else}
      <li class="muted">{t('schedule.exceptions_empty')}</li>
    {/each}
  </ul>
</section>

<style>
  .head {
    justify-content: space-between;
  }

  form {
    display: grid;
    gap: 0.75rem;
  }

  h3 {
    margin: 0;
    font-size: 1rem;
    font-weight: 500;
  }
</style>
