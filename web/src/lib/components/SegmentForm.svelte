<script lang="ts">
  import { untrack } from 'svelte';
  import {
    checkPlacement,
    savePlacement,
    type LocalTime,
    type Placement,
    type PlacementCheck,
    type Segment,
    type Show,
    type Slot,
    type Sound
  } from '#lib/api.ts';
  import Notice from '#lib/components/Notice.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { localTime, withSlot } from '#lib/segments.ts';
  import type { Actions } from '#lib/sensitive.svelte.ts';

  interface Props {
    shows: Show[];
    sounds: Sound[];
    slots: Slot[];
    /** Passage à modifier, ou rien pour un nouveau. */
    segment?: Segment;
    /** Rendez-vous déjà choisi. */
    preset?: { slot: Slot; date: string };
    actions: Actions;
    onsaved: () => void;
    oncancel: () => void;
  }

  let { shows, sounds, slots, segment, preset, actions, onsaved, oncancel }: Props = $props();

  // La page recrée le formulaire à chaque passage choisi : ces valeurs de départ suffisent.
  const blank = (): Placement => ({
    showId: segment?.showId ?? shows[0]?.id ?? '',
    soundId: segment?.soundId ?? '',
    date: segment?.date ?? '',
    time: segment?.time.slice(0, 5) ?? '',
    mode: segment?.mode ?? 'soft',
    slotId: segment?.slotId ?? null,
    toleranceMinutes: segment?.toleranceMinutes ?? 15,
    title: segment?.title ?? null,
    intro: segment?.intro ?? null,
    acceptConflict: false
  });

  const start = (): Placement =>
    preset
      ? withSlot({ ...blank(), showId: preset.slot.showId }, preset.slot, preset.date)
      : blank();

  let form = $state(untrack(start));
  let check = $state<PlacementCheck>();

  const show = $derived(shows.find((s) => s.id === form.showId));
  const ready = $derived(sounds.filter((s) => s.showId === form.showId && s.status === 'ready'));
  const showSlots = $derived(slots.filter((s) => s.showId === form.showId));
  const occurrences = $derived(
    showSlots.flatMap((slot) => slot.next.map((date) => ({ slot, date })))
  );
  const chosen = $derived(form.slotId ? `${form.slotId}|${form.date}` : '');

  // Toute saisie rend la vérification précédente caduque.
  const changed = () => (check = undefined);

  function pickSlot(value: string) {
    changed();
    const found = occurrences.find((o) => `${o.slot.id}|${o.date}` === value);
    form = found ? withSlot(form, found.slot, found.date) : { ...form, slotId: null };
  }

  function pickTime(free: LocalTime) {
    changed();
    form = { ...form, slotId: null, date: free.date, time: free.time.slice(0, 5) };
  }

  const submit = () =>
    actions.run(async () => {
      const placement = { ...form, soundId: form.soundId || (ready[0]?.id ?? '') };
      if (!check) {
        const result = await checkPlacement(placement, segment?.id);
        if (result.conflicts.length > 0 || result.shifted || result.repeated) {
          check = result;
          return;
        }
      }
      await savePlacement(
        { ...placement, acceptConflict: (check?.conflicts.length ?? 0) > 0 },
        segment?.id
      );
      onsaved();
    }, t('segments.saved'));
</script>

<form
  class="card segment-form"
  oninput={changed}
  onsubmit={(event) => {
    event.preventDefault();
    void submit();
  }}
>
  <h2>
    {segment ? t('segments.edit').replace('{title}', () => segment.title) : t('segments.place')}
  </h2>

  <div class="row">
    <label>
      {t('segments.show')}
      <select
        bind:value={form.showId}
        disabled={!!segment}
        onchange={() => (form = { ...form, soundId: '', slotId: null })}
      >
        {#each shows as option (option.id)}
          <option value={option.id}>{option.name}</option>
        {/each}
      </select>
    </label>
    <label>
      {t('segments.sound')}
      <select
        required
        value={form.soundId || (ready[0]?.id ?? '')}
        onchange={(event) => (form.soundId = event.currentTarget.value)}
      >
        {#each ready as sound (sound.id)}
          <option value={sound.id}>{sound.title}</option>
        {/each}
      </select>
    </label>
  </div>
  {#if ready.length === 0}
    <Notice kind="warning">{t('segments.no_sound')}</Notice>
  {/if}

  {#if occurrences.length > 0}
    <label>
      {t('segments.slot')}
      <select value={chosen} onchange={(event) => pickSlot(event.currentTarget.value)}>
        <option value="">{t('segments.free_time')}</option>
        {#each occurrences as { slot, date } (`${slot.id}|${date}`)}
          <option value="{slot.id}|{date}">{localTime(date, slot.time)}</option>
        {/each}
      </select>
    </label>
  {/if}

  <div class="row">
    <label>
      {t('segments.date')}
      <input type="date" required disabled={!!form.slotId} bind:value={form.date} />
    </label>
    <label>
      {t('segments.time')}
      <input type="time" required disabled={!!form.slotId} bind:value={form.time} />
    </label>
    <label>
      {t('segments.tolerance')}
      <input
        type="number"
        min="1"
        max="240"
        required
        disabled={!!form.slotId}
        bind:value={form.toleranceMinutes}
      />
    </label>
  </div>

  {#if show?.canPlaceStrict || form.mode === 'strict'}
    <label>
      {t('segments.mode')}
      <select bind:value={form.mode} disabled={!!form.slotId || !show?.canPlaceStrict}>
        <option value="soft">{t('segments.mode_soft')}</option>
        <option value="strict">{t('segments.mode_strict')}</option>
      </select>
    </label>
  {/if}

  <label>
    {t('segments.title')}
    <input maxlength="200" bind:value={form.title} />
    <small class="muted">{t('segments.title_hint')}</small>
  </label>
  <label>
    {t('segments.intro')}
    <textarea rows="3" maxlength="2000" bind:value={form.intro}></textarea>
  </label>

  {#if check}
    <Notice kind="warning">
      {#if check.shifted}
        <div>{t('segments.shifted').replace('{time}', () => check!.time.slice(0, 5))}</div>
      {/if}
      {#if check.repeated}
        <div>{t('segments.repeated')}</div>
      {/if}
      {#if check.conflicts.length > 0}
        <div>{t('segments.conflicts')}</div>
        <ul>
          {#each check.conflicts as conflict, index (index)}
            <li>
              {conflict.label ?? t('segments.conflict_hidden')}, {localTime(
                conflict.date,
                conflict.time
              )}
            </li>
          {/each}
        </ul>
        {#if check.freeTimes.length > 0}
          <div class="row">
            <span>{t('segments.free_times')}</span>
            {#each check.freeTimes as free (`${free.date} ${free.time}`)}
              <button type="button" class="ghost" onclick={() => pickTime(free)}>
                {localTime(free.date, free.time)}
              </button>
            {/each}
          </div>
        {:else}
          <div>{t('segments.no_free_time')}</div>
        {/if}
      {/if}
    </Notice>
  {/if}

  <div class="row">
    <button disabled={actions.busy || ready.length === 0}>
      {t(check?.conflicts.length ? 'segments.submit_anyway' : 'segments.submit')}
    </button>
    <button type="button" class="ghost" onclick={oncancel}>{t('common.cancel')}</button>
  </div>
</form>

<style>
  .segment-form {
    display: grid;
    gap: var(--space);
  }

  h2 {
    margin: 0;
  }
</style>
