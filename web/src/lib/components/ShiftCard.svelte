<script lang="ts">
  import {
    cancelReplacement,
    candidates,
    requestReplacement,
    type Candidate,
    type Shift
  } from '#lib/api.ts';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { isActive, period } from '#lib/planning.ts';
  import type { Actions } from '#lib/sensitive.svelte.ts';

  interface Props {
    shift: Shift;
    actions: Actions;
    onchange: () => Promise<void>;
  }

  let { shift, actions, onchange }: Props = $props();
  let people = $state.raw<Candidate[] | null>(null);
  let chosen = $state('');

  const open = () =>
    actions.run(async () => {
      chosen = '';
      people = await candidates(shift);
    });

  function send(event: SubmitEvent) {
    event.preventDefault();
    void actions.run(async () => {
      await requestReplacement(shift, chosen);
      people = null;
      await onchange();
    }, t('planning.sent'));
  }

  const cancel = () =>
    actions.run(async () => {
      await cancelReplacement(shift.replacement!.id);
      await onchange();
    });
</script>

<li class="card row">
  <strong>{shift.show}</strong>
  <span class="muted">{period(shift.start, shift.end)}</span>
  {#if shift.absent}
    <span class="badge wait">{t('planning.absent')}</span>
  {/if}
  {#if shift.replacement}
    <span class={['badge', shift.replacement.status === 'approved' ? 'ok' : 'wait']}>
      {t(`planning.status_${shift.replacement.status}`)} : {shift.replacement.substitute}
    </span>
  {/if}
  {#if isActive(shift.replacement)}
    <ConfirmButton
      label={t('planning.cancel_request')}
      warning={t('planning.cancel_confirm')}
      disabled={actions.busy}
      onconfirm={cancel}
    />
  {:else if people === null}
    <button type="button" class="ghost" disabled={actions.busy} onclick={open}>
      {t('planning.ask')}
    </button>
  {:else if people.length === 0}
    <span class="muted">{t('planning.no_colleague')}</span>
  {:else}
    <form class="row" onsubmit={send}>
      <label>
        {t('planning.colleague')}
        <select required bind:value={chosen}>
          <option value="" disabled></option>
          {#each people as person (person.id)}
            <option value={person.id}>
              {person.available
                ? t('planning.colleague_available').replace('{name}', () => person.name)
                : person.name}
            </option>
          {/each}
        </select>
      </label>
      <button type="submit" disabled={actions.busy}>{t('planning.send')}</button>
      <button type="button" class="ghost" onclick={() => (people = null)}>
        {t('common.cancel')}
      </button>
    </form>
  {/if}
</li>
