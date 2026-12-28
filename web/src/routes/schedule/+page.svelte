<script lang="ts">
  import Plus from '@lucide/svelte/icons/plus';
  import Undo from '@lucide/svelte/icons/undo-2';
  import { invalidateAll } from '$app/navigation';
  import { page } from '$app/state';
  import { untrack } from 'svelte';
  import {
    discardSchedule,
    previewSchedule,
    publishSchedule,
    restoreSchedule,
    type SchedulePreview,
    type ScheduleSlot,
    type Weekday
  } from '#lib/api.ts';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import ScheduleExceptions from '#lib/components/ScheduleExceptions.svelte';
  import SchedulePublish from '#lib/components/SchedulePublish.svelte';
  import SlotForm from '#lib/components/SlotForm.svelte';
  import WeekGrid from '#lib/components/WeekGrid.svelte';
  import { stationTime } from '#lib/date.ts';
  import { t } from '#lib/i18n/index.ts';
  import { conflictKeys, copyDay, describeIssue, replaceSlot, WEEK } from '#lib/schedule.ts';
  import { ScheduleEditor } from '#lib/schedule.svelte.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();
  const editor = untrack(() => (data.draft ? new ScheduleEditor(data.draft) : undefined));

  let view = $state<'published' | 'draft'>(untrack(() => (data.draft ? 'draft' : 'published')));
  let editing = $state.raw<ScheduleSlot>();
  let preview = $state.raw<SchedulePreview>();
  let copyFrom = $state<Weekday>('monday');
  let copyTo = $state<Weekday[]>([]);

  const names = $derived({
    ...Object.fromEntries(data.shows.map((show) => [show.id, show.name])),
    ...Object.fromEntries(data.clocks.map((clock) => [clock.id, clock.name])),
    ...data.published.shows,
    ...editor?.draft.shows
  });
  const programmes = $derived(
    data.shows.filter((show) => show.kind === 'program' && show.isActive)
  );
  const isNew = $derived(!editor?.content.slots.some((slot) => slot.key === editing?.key));

  const create = (day: Weekday, time: string) => {
    editing = {
      key: crypto.randomUUID(),
      day,
      time,
      durationMinutes: 60,
      kind: 'live',
      showId: programmes[0]?.id ?? null
    };
  };

  const update = (slots: ScheduleSlot[]) => {
    preview = undefined;
    actions.status = '';
    editor!.change({ slots });
  };

  const put = (slot: ScheduleSlot) => {
    update(replaceSlot(editor!.content.slots, slot));
    editing = undefined;
  };

  const remove = (slot: ScheduleSlot) => {
    update(editor!.content.slots.filter((s) => s.key !== slot.key));
    editing = undefined;
  };

  /** Le formulaire s'ouvre au-dessus de la grille : on l'amène à l'écran. */
  const reveal = (node: HTMLElement) => node.scrollIntoView({ block: 'nearest' });

  const refresh = async () => {
    preview = undefined;
    editing = undefined;
    await Promise.all([editor!.reload(), invalidateAll()]);
  };

  const act = (action: () => Promise<void>, done: string) =>
    actions.run(async () => {
      await action();
      await refresh();
    }, done);
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('schedule.heading'))}</title>
</svelte:head>

<main>
  <PageHeader
    title={t('schedule.heading')}
    subtitle={data.published.number === null
      ? t('schedule.none')
      : t('schedule.published')
          .replace('{number}', () => String(data.published.number))
          .replace('{date}', () => stationTime(data.published.publishedAt!))}
  >
    {#if editor}
      <div class="row">
        <div class="filters segmented" role="group" aria-label={t('schedule.view')}>
          {#each ['draft', 'published'] as const as value (value)}
            <button type="button" aria-pressed={view === value} onclick={() => (view = value)}>
              {t(`schedule.view_${value}`)}
            </button>
          {/each}
        </div>
        {#if view === 'draft'}
          <button type="button" class="ghost" disabled={!editor.canUndo} onclick={editor.undo}>
            <Undo size={18} strokeWidth={1.5} aria-hidden="true" />
            {t('schedule.undo')}
          </button>
          <button type="button" class="ghost" onclick={() => create('monday', '08:00')}>
            <Plus size={18} strokeWidth={1.5} aria-hidden="true" />
            {t('schedule.add')}
          </button>
          {#if editor.draft.isDraft}
            <ConfirmButton
              label={t('schedule.discard')}
              warning={t('schedule.discard_confirm')}
              disabled={actions.busy || editor.saving}
              onconfirm={() => act(() => discardSchedule(editor.draft), t('schedule.discarded'))}
            />
            <button
              type="button"
              disabled={actions.busy || editor.saving || editor.error !== ''}
              onclick={() =>
                actions.run(async () => {
                  preview = await previewSchedule();
                })}
            >
              {t('schedule.publish')}
            </button>
          {/if}
        {/if}
      </div>
    {/if}
  </PageHeader>

  <Messages {actions} />

  {#if view === 'draft' && editor}
    {#if editor.error}
      <Notice kind="error">
        {editor.error}
        <button type="button" class="ghost" onclick={() => void refresh()}>
          {t('schedule.reload')}
        </button>
      </Notice>
    {/if}

    <p class="muted" role="status">
      {editor.saving
        ? t('schedule.saving')
        : t(editor.draft.isDraft ? 'schedule.draft_open' : 'schedule.draft_clean')}
    </p>

    {#if preview}
      <div {@attach reveal}>
        <SchedulePublish
          {preview}
          busy={actions.busy}
          onpublish={(confirmGaps) =>
            act(() => publishSchedule(preview!.draft, confirmGaps), t('schedule.publish_done'))}
          oncancel={() => (preview = undefined)}
        />
      </div>
    {/if}

    {#if editing}
      {#key editing.key}
        <div {@attach reveal}>
          <SlotForm
            slot={editing}
            {isNew}
            shows={programmes}
            clocks={data.clocks}
            onsave={put}
            onremove={() => remove(editing!)}
            oncancel={() => (editing = undefined)}
          />
        </div>
      {/key}
    {/if}

    <section class="card">
      <h2>{t('schedule.grid')}</h2>
      <p class="muted">{t('schedule.grid_help')}</p>
      <WeekGrid
        slots={editor.content.slots}
        {names}
        appointments={data.appointments}
        conflicts={conflictKeys(editor.draft.issues)}
        onchange={put}
        onedit={(slot) => (editing = slot)}
        oncreate={create}
        onremove={remove}
      />
    </section>

    <section class="card">
      <h2>{t('schedule.issues')}</h2>
      <ul class="issues">
        {#each editor.draft.issues as issue, index (index)}
          {const slot = $derived(editor.content.slots.find((s) => s.key === issue.keys.at(-1)))}
          <li class="row">
            <span class={['badge', issue.type === 'gap' ? 'wait' : 'alert']}>
              {t(`schedule.tag_${issue.type}`)}
            </span>
            <span class="what">{describeIssue(issue, editor.content, names)}</span>
            <!-- Seule la semaine type se corrige d'ici : une date se règle dans les exceptions. -->
            {#if issue.date === null && issue.type === 'gap'}
              <button type="button" class="ghost" onclick={() => create(issue.day, issue.time)}>
                {t('schedule.fill')}
              </button>
            {:else if issue.date === null && slot}
              <button type="button" class="ghost" onclick={() => (editing = slot)}>
                {t('schedule.fix')}
              </button>
            {/if}
          </li>
        {:else}
          <li class="muted">{t('schedule.issues_none')}</li>
        {/each}
      </ul>
    </section>

    <ScheduleExceptions
      exceptions={editor.content.exceptions}
      slots={editor.content.slots}
      {names}
      shows={programmes}
      clocks={data.clocks}
      onchange={(exceptions) => {
        preview = undefined;
        editor.change({ exceptions });
      }}
    />

    <form
      class="card"
      onsubmit={(event) => {
        event.preventDefault();
        update(copyDay(editor.content.slots, copyFrom, copyTo, () => crypto.randomUUID()));
        copyTo = [];
      }}
    >
      <h2>{t('schedule.copy')}</h2>
      <div class="row">
        <label>
          {t('schedule.copy_from')}
          <select bind:value={copyFrom}>
            {#each WEEK as day (day)}
              <option value={day}>{t(`schedule.${day}`)}</option>
            {/each}
          </select>
        </label>
        <fieldset class="row chips">
          <legend>{t('schedule.copy_to')}</legend>
          {#each WEEK as day (day)}
            <label>
              <input type="checkbox" value={day} disabled={day === copyFrom} bind:group={copyTo} />
              {t(`schedule.${day}`)}
            </label>
          {/each}
        </fieldset>
        <button disabled={!copyTo.some((day) => day !== copyFrom)}>{t('schedule.copy_run')}</button>
      </div>
      <p class="muted">{t('schedule.copy_hint')}</p>
    </form>

    {#if data.versions.length > 0}
      <section class="card">
        <h2>{t('schedule.versions')}</h2>
        <ul class="list-plain">
          {#each data.versions as version (version.id)}
            <li class="row">
              <span>
                {t('schedule.version')
                  .replace('{number}', () => String(version.number))
                  .replace('{date}', () => stationTime(version.publishedAt))
                  .replace('{author}', () => version.author)}
              </span>
              {#if version.isCurrent}
                <span class="badge ok">{t('schedule.current')}</span>
              {:else}
                <ConfirmButton
                  label={t('schedule.restore')}
                  warning={t('schedule.restore_confirm')}
                  disabled={actions.busy || editor.saving}
                  onconfirm={() =>
                    act(() => restoreSchedule(version.id, editor.draft), t('schedule.restored'))}
                />
              {/if}
            </li>
          {/each}
        </ul>
      </section>
    {/if}
  {:else if data.published.number === null}
    <Empty text={t('schedule.empty')} />
  {:else}
    <section class="card">
      <h2>{t('schedule.grid')}</h2>
      <WeekGrid slots={data.published.slots} {names} appointments={data.appointments} />
    </section>
    <ScheduleExceptions
      exceptions={data.published.exceptions}
      slots={data.published.slots}
      {names}
    />
  {/if}
</main>

<style>
  fieldset {
    margin: 0;
    padding: 0.5rem 0;
    border: none;
  }

  .segmented {
    display: flex;
    padding: 4px;
    border-radius: var(--radius-control);
    background: var(--surface-1);
  }

  .issues {
    margin: 0;
    padding: 0;
    list-style: none;
  }

  .issues li {
    padding-block: 0.6rem;
    border-bottom: 1px solid var(--surface-2);
    animation: rise 220ms ease-out backwards;
  }

  .what {
    flex: 1;
    min-width: 12rem;
  }

  .alert {
    background: color-mix(in srgb, var(--state-alert) 14%, var(--surface-1));
  }
</style>
