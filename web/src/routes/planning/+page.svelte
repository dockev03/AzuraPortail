<script lang="ts">
  import { invalidateAll } from '$app/navigation';
  import { page } from '$app/state';
  import {
    addAbsence,
    addAvailability,
    answerReplacement,
    cancelReplacement,
    decideReplacement,
    removeAbsence,
    removeAvailability,
    type Weekday
  } from '#lib/api.ts';
  import CalendarCard from '#lib/components/CalendarCard.svelte';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import ShiftCard from '#lib/components/ShiftCard.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { dayList, replacementText } from '#lib/planning.ts';
  import { shortDate, WEEK } from '#lib/schedule.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();
  const view = $derived(data.planning);

  let person = $state('');
  let from = $state('');
  let to = $state('');
  let days = $state<Weekday[]>([]);
  let start = $state('18:00');
  let end = $state('22:00');
  /** Une émission quotidienne donne des dizaines de créneaux : on en montre peu d'abord. */
  let shown = $state(8);

  const act = (action: () => Promise<void>) =>
    actions.run(async () => {
      await action();
      await invalidateAll();
    });

  function declare(event: SubmitEvent) {
    event.preventDefault();
    void act(async () => {
      await addAbsence(from, to, person || null);
      from = to = '';
    });
  }

  function offer(event: SubmitEvent) {
    event.preventDefault();
    void act(async () => {
      await addAvailability(days, `${start}:00`, `${end}:00`);
      days = [];
    });
  }

  const absenceText = (absence: { name: string; from: string; to: string }) =>
    t('planning.absence_line')
      .replace('{name}', () => absence.name)
      .replace('{from}', () => shortDate(absence.from))
      .replace('{to}', () => shortDate(absence.to));
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('planning.heading'))}</title>
</svelte:head>

<main>
  <PageHeader title={t('planning.heading')} subtitle={t('planning.subtitle')} />

  <Messages {actions} />

  {#if view.requests.length > 0}
    <section class="card">
      <h2>{t('planning.requests')}</h2>
      <ul class="list-plain">
        {#each view.requests as request (request.id)}
          <li class="row">
            <span>{replacementText(request)}</span>
            <span class={['badge', request.status === 'approved' ? 'ok' : 'wait']}>
              {t(`planning.status_${request.status}`)}
            </span>
            {#if request.status === 'proposed'}
              <button
                type="button"
                disabled={actions.busy}
                onclick={() => act(() => answerReplacement(request.id, true))}
              >
                {t('planning.accept')}
              </button>
              <button
                type="button"
                class="ghost"
                disabled={actions.busy}
                onclick={() => act(() => answerReplacement(request.id, false))}
              >
                {t('planning.decline')}
              </button>
            {/if}
          </li>
        {/each}
      </ul>
    </section>
  {/if}

  {#if view.followed.length > 0}
    <section class="card">
      <h2>{t('planning.to_follow')}</h2>
      <ul class="list-plain">
        {#each view.followed as followed (followed.id)}
          <li class="row">
            <span>{replacementText(followed)}</span>
            <span class={['badge', followed.status === 'approved' ? 'ok' : 'wait']}>
              {t(`planning.status_${followed.status}`)}
            </span>
            {#if followed.status === 'accepted'}
              <button
                type="button"
                disabled={actions.busy}
                onclick={() => act(() => decideReplacement(followed.id, true))}
              >
                {t('planning.approve')}
              </button>
              <button
                type="button"
                class="ghost"
                disabled={actions.busy}
                onclick={() => act(() => decideReplacement(followed.id, false))}
              >
                {t('planning.reject')}
              </button>
            {/if}
            <ConfirmButton
              label={t('planning.cancel_request')}
              warning={t('planning.cancel_confirm')}
              disabled={actions.busy}
              onconfirm={() => act(() => cancelReplacement(followed.id))}
            />
          </li>
        {/each}
      </ul>
    </section>
  {/if}

  <section>
    <h2>{t('planning.shifts')}</h2>
    {#if view.shifts.length === 0}
      <p class="muted">{t('planning.no_shift')}</p>
    {:else}
      <ul class="list-plain">
        {#each view.shifts.slice(0, shown) as shift (`${shift.date}/${shift.slotKey}`)}
          <ShiftCard {shift} {actions} onchange={invalidateAll} />
        {/each}
      </ul>
      {#if view.shifts.length > shown}
        <button type="button" class="ghost" onclick={() => (shown = view.shifts.length)}>
          {t('planning.more_shifts').replace('{count}', () => String(view.shifts.length - shown))}
        </button>
      {/if}
    {/if}
  </section>

  <section class="card">
    <h2>{t('planning.absences')}</h2>
    <p class="muted">{t('planning.absence_hint')}</p>
    <ul class="list-plain">
      {#each view.absences as absence (absence.id)}
        <li class="row">
          <span>{absenceText(absence)}</span>
          <button
            type="button"
            class="ghost"
            disabled={actions.busy}
            onclick={() => act(() => removeAbsence(absence.id))}
          >
            {t('planning.remove')}
          </button>
        </li>
      {:else}
        <li class="muted">{t('planning.no_absence')}</li>
      {/each}
    </ul>
    <form class="row" onsubmit={declare}>
      {#if view.manages}
        <label>
          {t('planning.person')}
          <select bind:value={person}>
            <option value="">{t('planning.myself')}</option>
            {#each view.people as other (other.id)}
              <option value={other.id}>{other.name}</option>
            {/each}
          </select>
        </label>
      {/if}
      <label>
        {t('planning.from_date')}
        <input type="date" required bind:value={from} />
      </label>
      <label>
        {t('planning.to_date')}
        <input type="date" required min={from} bind:value={to} />
      </label>
      <button type="submit" disabled={actions.busy}>{t('planning.add')}</button>
    </form>

    {#if view.team.length > 0}
      <h3>{t('planning.team')}</h3>
      <ul class="list-plain">
        {#each view.team as absence (absence.id)}
          <li class="row">
            <span>{absenceText(absence)}</span>
            {#if view.manages}
              <button
                type="button"
                class="ghost"
                disabled={actions.busy}
                onclick={() => act(() => removeAbsence(absence.id))}
              >
                {t('planning.remove')}
              </button>
            {/if}
          </li>
        {/each}
      </ul>
    {/if}
  </section>

  <section class="card">
    <h2>{t('planning.availabilities')}</h2>
    <p class="muted">{t('planning.availability_hint')}</p>
    <ul class="list-plain">
      {#each view.availabilities as window (window.id)}
        <li class="row">
          <span>{dayList(window.days)} : {window.from.slice(0, 5)} – {window.to.slice(0, 5)}</span>
          <button
            type="button"
            class="ghost"
            disabled={actions.busy}
            onclick={() => act(() => removeAvailability(window.id))}
          >
            {t('planning.remove')}
          </button>
        </li>
      {/each}
    </ul>
    <form onsubmit={offer}>
      <fieldset class="row">
        <legend>{t('planning.days')}</legend>
        {#each WEEK as day (day)}
          <label class="check">
            <input type="checkbox" value={day} bind:group={days} />
            {t(`schedule.${day}`)}
          </label>
        {/each}
      </fieldset>
      <div class="row">
        <label>
          {t('planning.from_time')}
          <input type="time" required bind:value={start} />
        </label>
        <label>
          {t('planning.to_time')}
          <input type="time" required bind:value={end} />
        </label>
        <button type="submit" disabled={actions.busy || days.length === 0}>
          {t('planning.add')}
        </button>
      </div>
    </form>
  </section>

  <CalendarCard {actions} />
</main>

<style>
  fieldset {
    margin: 0 0 0.75rem;
    padding: 0;
    border: 0;
    gap: 1rem;
  }
</style>
