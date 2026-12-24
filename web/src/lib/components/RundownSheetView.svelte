<script lang="ts">
  import ArrowDown from '@lucide/svelte/icons/arrow-down';
  import ArrowUp from '@lucide/svelte/icons/arrow-up';
  import Lock from '@lucide/svelte/icons/lock';
  import Pencil from '@lucide/svelte/icons/pencil';
  import Trash from '@lucide/svelte/icons/trash-2';
  import { onMount } from 'svelte';
  import {
    addRundownLine,
    ApiError,
    lockRundownLine,
    moveRundownLine,
    openRundown,
    removeRundownLine,
    restoreRundownLine,
    rundownSheet,
    unlockRundownLine,
    updateRundownLine,
    type RundownContent,
    type RundownLine,
    type RundownSheet
  } from '#lib/api.ts';
  import Notice from '#lib/components/Notice.svelte';
  import RundownLineForm from '#lib/components/RundownLineForm.svelte';
  import { stationTime } from '#lib/date.ts';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import {
    afterFor,
    clockOf,
    contentOf,
    cuttableSeconds,
    emptyContent,
    formatDuration
  } from '#lib/rundown.ts';
  import type { Actions } from '#lib/sensitive.svelte.ts';

  interface Props {
    date: string;
    blockKey: string;
    userId: string;
    actions: Actions;
  }

  let { date, blockKey, userId, actions }: Props = $props();

  /** Rythme de lecture des changements des autres, puis de prolongation de son verrou. */
  const REFRESH = 5_000;
  const HEARTBEAT = 20_000;

  let view = $state.raw<RundownSheet>();
  let failure = $state('');
  let editing = $state.raw<RundownLine>();
  let removed = $state('');
  let dragged = $state('');
  let added = $state(0);

  const load = async () => {
    try {
      view = await rundownSheet(date, blockKey);
      failure = '';
    } catch (cause) {
      failure = cause instanceof ApiError ? cause.message : errorMessage(undefined);
    }
  };

  onMount(() => {
    void (async () => {
      await load();
      // Enregistre les écrans publicitaires dès qu'une personne autorisée ouvre la page.
      if (view?.canWrite && !view.sheet.slot.orphan) {
        await actions.run(() => openRundown(date, blockKey));
        await load();
      }
    })();
    const refresh = setInterval(() => void load(), REFRESH);
    const heartbeat = setInterval(() => {
      if (editing) void lockRundownLine(editing.id).catch(() => undefined);
    }, HEARTBEAT);
    return () => {
      clearInterval(refresh);
      clearInterval(heartbeat);
      if (editing) void unlockRundownLine(editing.id).catch(() => undefined);
    };
  });

  const act = async (action: () => Promise<unknown>, done = '') => {
    await actions.run(async () => {
      await action();
    }, done);
    await load();
  };

  const lines = $derived(view?.sheet.lines ?? []);
  const writable = $derived(view?.canWrite === true);
  const heldByOther = (line: RundownLine) => line.lockedById !== null && line.lockedById !== userId;

  const edit = async (line: RundownLine) => {
    if (editing) await unlockRundownLine(editing.id).catch(() => undefined);
    editing = undefined;
    await actions.run(async () => {
      await lockRundownLine(line.id);
      await load();
      // La version relue sous verrou : rien ne peut plus la changer.
      editing = view!.sheet.lines.find((other) => other.id === line.id);
    });
  };

  const close = async () => {
    const held = editing;
    editing = undefined;
    if (held) await act(() => unlockRundownLine(held.id));
  };

  const save = async (content: RundownContent) => {
    const held = editing!;
    await act(async () => {
      await updateRundownLine(held.id, held.version, content);
      editing = undefined;
    });
  };

  const add = async (content: RundownContent) => {
    await act(async () => {
      await addRundownLine(date, blockKey, content);
      added++;
    }, t('rundown.added'));
  };

  const move = (id: string, target: number) => {
    const after = afterFor(lines, id, target);
    if (after !== false) void act(() => moveRundownLine(id, after));
  };

  const remove = async (line: RundownLine) => {
    await act(async () => {
      await removeRundownLine(line.id);
      removed = line.id;
    }, t('rundown.removed'));
  };

  const drift = (seconds: number) =>
    t(seconds > 0 ? 'rundown.drift_late' : 'rundown.drift_early').replace('{duration}', () =>
      formatDuration(seconds)
    );

  const total = (seconds: number) =>
    seconds === 0
      ? t('rundown.total_ok')
      : t(seconds > 0 ? 'rundown.total_over' : 'rundown.total_under').replace('{duration}', () =>
          formatDuration(seconds)
        );
</script>

{#if failure}
  <Notice kind="error">{failure}</Notice>
{/if}

{#if view}
  {const sheet = $derived(view.sheet)}
  <section class="card">
    <h2>{view.show} · {stationTime(sheet.slot.start)} → {clockOf(sheet.slot.end)}</h2>
    {#if sheet.slot.orphan}
      <Notice kind="warning">{t('rundown.orphan_help')}</Notice>
    {/if}
    <p class="row">
      <span>{t('rundown.end').replace('{time}', () => clockOf(sheet.computedEnd))}</span>
      <span class={['badge', sheet.driftSeconds > 0 ? 'wait' : 'ok']}>
        {total(sheet.driftSeconds)}
      </span>
      {#if cuttableSeconds(lines) > 0}
        <span class="muted">
          {t('rundown.cuttable').replace('{duration}', () =>
            formatDuration(cuttableSeconds(lines))
          )}
        </span>
      {/if}
    </p>

    {#if removed}
      <p class="no-print">
        <button
          type="button"
          class="ghost"
          onclick={() => {
            const id = removed;
            removed = '';
            void act(() => restoreRundownLine(id));
          }}
        >
          {t('rundown.undo')}
        </button>
      </p>
    {/if}

    {#if lines.length === 0}
      <p class="muted">{t('rundown.empty')}</p>
    {:else}
      <div class="scroll">
        <table>
          <thead>
            <tr>
              <th>{t('rundown.time')}</th>
              <th>{t('rundown.type')}</th>
              <th>{t('rundown.content')}</th>
              <th>{t('rundown.duration')}</th>
              {#if writable}
                <th class="no-print">{t('rundown.actions')}</th>
              {/if}
            </tr>
          </thead>
          <tbody>
            {#each lines as line, index (line.id)}
              <tr
                class={line.type}
                draggable={writable && !heldByOther(line) && editing?.id !== line.id}
                ondragstart={(event) => {
                  dragged = line.id;
                  event.dataTransfer?.setData('text/plain', line.id);
                }}
                ondragover={(event) => {
                  if (dragged) event.preventDefault();
                }}
                ondrop={(event) => {
                  event.preventDefault();
                  move(dragged, index);
                  dragged = '';
                }}
                ondragend={() => (dragged = '')}
              >
                <td>
                  {clockOf(line.start)}
                  {#if line.fixedTime}
                    <small class="muted">({t('rundown.fixed')})</small>
                  {/if}
                  {#if line.driftSeconds}
                    <span class="badge wait">{drift(line.driftSeconds)}</span>
                  {/if}
                  {#if line.tooLate}
                    <span class="badge wait">{t('rundown.too_late')}</span>
                  {/if}
                </td>
                <td>{t(`rundown.type_${line.type}`)}</td>
                <td>
                  {#if editing?.id === line.id}
                    <RundownLineForm
                      initial={contentOf(editing)}
                      sounds={view.sounds}
                      submit={t('common.save')}
                      busy={actions.busy}
                      onsave={save}
                      oncancel={close}
                    />
                  {:else}
                    <span class="label">{line.label}</span>
                    {#if line.artist}
                      <span class="muted">· {line.artist}</span>
                    {/if}
                    {#if line.toCut}
                      <span class="badge">{t('rundown.to_cut')}</span>
                    {/if}
                    {#if line.latestStart}
                      <span class="muted">
                        {t('rundown.latest').replace('{time}', () => clockOf(line.latestStart!))}
                      </span>
                    {/if}
                    {#if heldByOther(line)}
                      <span class="badge wait">
                        <Lock size={14} strokeWidth={1.5} aria-hidden="true" />
                        {t('rundown.locked_by').replace('{name}', () => line.lockedBy ?? '')}
                      </span>
                    {/if}
                  {/if}
                </td>
                <td>{formatDuration(line.durationSeconds)}</td>
                {#if writable}
                  <td class="no-print">
                    <div class="row actions">
                      <button
                        type="button"
                        class="ghost"
                        aria-label={t('rundown.up')}
                        disabled={index === 0 || heldByOther(line) || actions.busy}
                        onclick={() => move(line.id, index - 1)}
                      >
                        <ArrowUp size={16} strokeWidth={1.5} aria-hidden="true" />
                      </button>
                      <button
                        type="button"
                        class="ghost"
                        aria-label={t('rundown.down')}
                        disabled={index === lines.length - 1 || heldByOther(line) || actions.busy}
                        onclick={() => move(line.id, index + 1)}
                      >
                        <ArrowDown size={16} strokeWidth={1.5} aria-hidden="true" />
                      </button>
                      {#if line.type !== 'ad_break'}
                        <button
                          type="button"
                          class="ghost"
                          aria-label={t('common.edit')}
                          disabled={heldByOther(line) || actions.busy}
                          onclick={() => void edit(line)}
                        >
                          <Pencil size={16} strokeWidth={1.5} aria-hidden="true" />
                        </button>
                        <button
                          type="button"
                          class="ghost"
                          aria-label={t('rundown.remove')}
                          disabled={heldByOther(line) || actions.busy}
                          onclick={() => void remove(line)}
                        >
                          <Trash size={16} strokeWidth={1.5} aria-hidden="true" />
                        </button>
                      {/if}
                    </div>
                  </td>
                {/if}
              </tr>
            {/each}
          </tbody>
        </table>
      </div>
    {/if}
  </section>

  {#if writable && !sheet.slot.orphan}
    <section class="card no-print">
      <h2>{t('rundown.add')}</h2>
      {#key added}
        <RundownLineForm
          initial={emptyContent()}
          sounds={view.sounds}
          submit={t('rundown.add')}
          busy={actions.busy}
          onsave={add}
        />
      {/key}
    </section>
  {/if}
{/if}

<style>
  .label {
    white-space: pre-line;
  }

  .actions {
    flex-wrap: nowrap;
    gap: 0.25rem;
  }

  .actions button {
    padding-inline: 0.5em;
  }

  tr[draggable='true'] {
    cursor: grab;
  }

  /* Une couleur par type, toujours doublée du nom dans la colonne Type. */
  tr td:first-child {
    border-inline-start: 4px solid var(--surface-2);
  }

  tr.sound td:first-child {
    border-color: var(--color-secondary);
  }

  tr.mic td:first-child {
    border-color: var(--color-primary-strong);
  }

  tr.title td:first-child {
    border-color: var(--state-live);
  }

  tr.ad_break td:first-child {
    border-color: var(--state-soon);
  }
</style>
