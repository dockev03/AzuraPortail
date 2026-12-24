<script lang="ts">
  import {
    createSlot,
    removeSlot,
    setFallback,
    type Show,
    type Slot,
    type Sound,
    type Weekday
  } from '#lib/api.ts';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { localTime } from '#lib/segments.ts';
  import type { Actions } from '#lib/sensitive.svelte.ts';

  interface Props {
    shows: Show[];
    slots: Slot[];
    sounds: Sound[];
    actions: Actions;
    onchanged: () => Promise<void>;
  }

  let { shows, slots, sounds, actions, onchanged }: Props = $props();

  const week: Weekday[] = [
    'monday',
    'tuesday',
    'wednesday',
    'thursday',
    'friday',
    'saturday',
    'sunday'
  ];

  let chosen = $state('');
  const showId = $derived(chosen || (shows[0]?.id ?? ''));
  let days = $state<Weekday[]>([]);
  let time = $state('');
  let toleranceMinutes = $state(15);
  let mode = $state<Slot['mode']>('soft');

  const name = (id: string) => shows.find((s) => s.id === id)?.name ?? '';
  const names = (list: Weekday[]) =>
    week
      .filter((day) => list.includes(day))
      .map((day) => t(`slots.${day}`))
      .join(', ');

  const add = () =>
    actions.run(async () => {
      await createSlot(showId, { days, time, toleranceMinutes, mode });
      days = [];
      await onchanged();
    }, t('slots.saved'));

  const choosable = (slot: Slot) =>
    sounds.filter((s) => s.showId === slot.showId && s.status === 'ready' && !s.isExpired);

  const fallback = (id: string, soundId: string) =>
    actions.run(async () => {
      await setFallback(id, soundId || null);
      await onchanged();
    }, t('slots.saved'));

  const remove = (id: string) =>
    actions.run(async () => {
      await removeSlot(id);
      await onchanged();
    });
</script>

<section class="card">
  <h2>{t('slots.heading')}</h2>
  <ul class="list-plain">
    {#each slots as slot (slot.id)}
      <li class="row">
        <strong>{slot.time.slice(0, 5)}</strong>
        <span>{name(slot.showId)}</span>
        <span class="muted">{names(slot.days)}</span>
        {#if slot.mode === 'strict'}
          <span class="badge">{t('segments.strict')}</span>
        {/if}
        <label class="fallback">
          {t('slots.fallback')}
          <select
            value={slot.fallbackSoundId ?? ''}
            disabled={actions.busy}
            onchange={(event) => fallback(slot.id, event.currentTarget.value)}
          >
            <option value="">{t('slots.no_fallback')}</option>
            {#if slot.fallbackSoundId && !choosable(slot).some((s) => s.id === slot.fallbackSoundId)}
              <option value={slot.fallbackSoundId}>{slot.fallback}</option>
            {/if}
            {#each choosable(slot) as sound (sound.id)}
              <option value={sound.id}>
                {sound.title}{sound.expires
                  ? ` (${t('sounds.expires').replace('{date}', () => localTime(sound.expires!.date, sound.expires!.time))})`
                  : ''}
              </option>
            {/each}
          </select>
        </label>
        <ConfirmButton
          label={t('slots.remove')}
          warning={t('slots.remove_confirm')}
          disabled={actions.busy}
          onconfirm={() => remove(slot.id)}
        />
      </li>
    {:else}
      <li class="muted">{t('slots.empty')}</li>
    {/each}
  </ul>

  <form
    class="slot-form"
    onsubmit={(event) => {
      event.preventDefault();
      void add();
    }}
  >
    <div class="row">
      <label>
        {t('segments.show')}
        <select value={showId} onchange={(event) => (chosen = event.currentTarget.value)}>
          {#each shows as show (show.id)}
            <option value={show.id}>{show.name}</option>
          {/each}
        </select>
      </label>
      <label>{t('slots.time')} <input type="time" required bind:value={time} /></label>
      <label>
        {t('segments.tolerance')}
        <input type="number" min="1" max="240" required bind:value={toleranceMinutes} />
      </label>
      <label>
        {t('segments.mode')}
        <select bind:value={mode}>
          <option value="soft">{t('segments.mode_soft')}</option>
          <option value="strict">{t('segments.mode_strict')}</option>
        </select>
      </label>
    </div>
    <fieldset class="row">
      <legend>{t('slots.days')}</legend>
      {#each week as day (day)}
        <label class="check">
          <input type="checkbox" value={day} bind:group={days} />
          {t(`slots.${day}`)}
        </label>
      {/each}
    </fieldset>
    <div>
      <button disabled={actions.busy || days.length === 0 || !showId}>{t('slots.add')}</button>
    </div>
  </form>
</section>

<style>
  .slot-form {
    display: grid;
    gap: var(--space);
  }

  fieldset {
    margin: 0;
    padding: var(--space);
    border: 1px solid var(--surface-2);
    border-radius: var(--radius-block);
  }
</style>
