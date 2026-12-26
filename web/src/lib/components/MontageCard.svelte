<script lang="ts">
  /* eslint-disable svelte/no-navigation-without-resolve -- fichiers servis par l'API, pas des pages */
  import Download from '@lucide/svelte/icons/download';
  import Scissors from '@lucide/svelte/icons/scissors';
  import Upload from '@lucide/svelte/icons/upload';
  import { invalidateAll } from '$app/navigation';
  import {
    acceptMontage,
    addMontageComment,
    ApiError,
    deliverMontage,
    editSound,
    montageAction,
    removeMontageComment,
    returnMontage,
    updateMontage,
    type MontageComment,
    type MontageTask,
    type SoundVersion
  } from '#lib/api.ts';
  import { duration } from '#lib/audio.ts';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import MontageOrderForm from '#lib/components/MontageOrderForm.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import SoundEditor from '#lib/components/SoundEditor.svelte';
  import SoundPlayer from '#lib/components/SoundPlayer.svelte';
  import type { SoundEdit } from '#lib/edits.ts';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import { commentable, markers, rankOf, sortComments } from '#lib/montage.ts';
  import type { Actions } from '#lib/sensitive.svelte.ts';
  import { uploadSound } from '#lib/upload.ts';

  let { task, actions }: { task: MontageTask; actions: Actions } = $props();

  const base = $derived(`/api/montage/${task.id}`);
  const sound = $derived({ id: task.soundId, title: task.title });
  const run = (action: () => Promise<unknown>, done = '') =>
    actions.run(async () => {
      try {
        await action();
      } finally {
        // Même refusée : la tâche a pu changer sous nos yeux.
        await invalidateAll();
      }
    }, done);

  const versions = $derived(commentable(task));
  const last = $derived(task.delivered.at(-1));
  // Un nouveau rendu reprend la main sur ce qu'on écoutait : c'est lui qu'on accepte ou renvoie.
  let chosenRender = $derived<string | undefined>(last?.id);
  const render = $derived(task.delivered.find((v) => v.id === chosenRender) ?? last);
  /** La version que visent les commentaires : celle qu'on a choisie, sinon le dernier rendu. */
  let commented = $derived<string | undefined>(last?.id);
  const target = $derived(versions.find((v) => v.id === commented) ?? last ?? task.source);

  let positions = $state<Record<string, number>>({});
  let players = $state<Record<string, SoundPlayer | undefined>>({});
  const sorted = $derived(sortComments(task.comments, target?.id ?? ''));
  const here = $derived(Math.round((positions[target?.id ?? ''] ?? 0) * 1000));

  const versionName = (id: string) => {
    const rank = rankOf(task, id);
    return rank > 0
      ? t('montage.on_render').replace('{number}', () => String(rank))
      : t('montage.on_source');
  };

  function listen(comment: MontageComment) {
    commented = comment.versionId;
    if (task.delivered.some((v) => v.id === comment.versionId)) chosenRender = comment.versionId;
    // Le lecteur du rendu choisi n'existe qu'après l'affichage.
    requestAnimationFrame(() => players[comment.versionId]?.play((comment.positionMs ?? 0) / 1000));
  }

  let text = $state('');
  let placed = $state(true);
  function comment(event: SubmitEvent) {
    event.preventDefault();
    if (!target) return;
    const added = { versionId: target.id, positionMs: placed ? here : null, text };
    void run(async () => {
      await addMontageComment(task.id, added);
      text = '';
    });
  }

  let reason = $state('');
  let changing = $state(false);
  let cutting = $state(false);
  const savedEdit = $derived(
    task.draft?.edit ?? task.delivered.findLast((v) => v.edit)?.edit ?? null
  );
  const cut = (edit: SoundEdit) =>
    run(async () => {
      await editSound(base, edit);
      cutting = false;
    });

  let percent = $state<number>();
  async function send(input: HTMLInputElement) {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    percent = 0;
    actions.error = '';
    try {
      await uploadSound({ montageTaskId: task.id }, file, {
        progress: (ratio) => (percent = Math.floor(ratio * 100))
      });
    } catch (cause) {
      actions.error = cause instanceof ApiError ? cause.message : errorMessage(undefined);
    }
    percent = undefined;
    await invalidateAll();
  }

  const dueText = $derived(
    `${task.due.date.split('-').reverse().join('/')} ${task.due.time.slice(0, 5)}`
  );
</script>

{#snippet player(version: SoundVersion)}
  {#key version.id}
    <SoundPlayer
      bind:this={players[version.id]}
      bind:time={() => positions[version.id] ?? 0, (value) => (positions[version.id] = value)}
      {sound}
      {version}
      source="{base}/preview"
      markers={markers(task.comments, version)}
    />
  {/key}
{/snippet}

<li class="card row">
  <strong>{task.title}</strong>
  <span class="badge">{task.show}</span>
  <span class={['badge', task.status === 'accepted' ? 'ok' : 'wait']}>
    {t(`montage.status_${task.status}`)}
  </span>
  {#if task.isOverdue}
    <span class="badge wait">{t('montage.overdue')}</span>
  {/if}
  <span class="muted">{t('montage.due').replace('{date}', () => dueText)}</span>
  <span class="full muted">
    {t('montage.people')
      .replace('{requester}', () => task.requester)
      .replace('{editor}', () => task.editor ?? t('montage.nobody'))}
  </span>

  {#if task.instructions}
    <p class="full instructions">{task.instructions}</p>
  {/if}
  {#if task.status === 'returned' && task.returnReason}
    <div class="full">
      <Notice kind="warning">
        {t('montage.return_reason').replace('{reason}', () => task.returnReason ?? '')}
      </Notice>
    </div>
  {/if}

  {#if task.source}
    <div class="sides full">
      <section aria-label={t('montage.source')}>
        <h3>{t('montage.source')}</h3>
        {@render player(task.source)}
        {#if task.seat === 'manager' || task.seat === 'editor'}
          <a href="{base}/source" download>
            <Download size={18} strokeWidth={1.5} aria-hidden="true" />
            {t('montage.download')}
          </a>
        {/if}
      </section>

      <section aria-label={t('montage.render')}>
        <h3>{t('montage.render')}</h3>
        {#if task.delivered.length > 1}
          <div class="row filters" role="group" aria-label={t('montage.render')}>
            {#each task.delivered as candidate, i (candidate.id)}
              <button
                type="button"
                aria-pressed={candidate.id === render?.id}
                onclick={() => (chosenRender = candidate.id)}
              >
                {t('montage.render_number').replace('{number}', () => String(i + 1))}
              </button>
            {/each}
          </div>
        {/if}
        {#if render}
          {@render player(render)}
        {:else}
          <p class="muted">{t('montage.no_render')}</p>
        {/if}
      </section>
    </div>
  {/if}

  {#if task.canWork}
    <div class="full work">
      {#if task.renderStatus === 'processing'}
        <span class="badge wait" role="status">{t('montage.rendering')}</span>
      {:else}
        {#if task.renderStatus === 'failed'}
          <Notice kind="error">
            {task.renderError
              ? t(`sounds.rejected_${task.renderError}`)
              : t('montage.render_failed')}
          </Notice>
        {/if}
        {#if task.draft}
          <p>{t('montage.draft')}</p>
          {@render player(task.draft)}
          <div>
            <button
              type="button"
              disabled={actions.busy}
              onclick={() => run(() => deliverMontage(task.id, task.draft!.id))}
            >
              {t('montage.deliver')}
            </button>
          </div>
        {/if}
        <div class="row">
          {#if percent === undefined}
            <label class="file">
              <Upload size={18} strokeWidth={1.5} aria-hidden="true" />
              {t('montage.send_file')}
              <input
                type="file"
                accept="audio/*,.mp3,.wav,.flac,.aac,.ogg"
                onchange={(event) => send(event.currentTarget)}
              />
            </label>
          {:else}
            <span role="status">
              {t('montage.sending').replace('{percent}', () => String(percent))}
            </span>
          {/if}
          {#if !cutting}
            <button type="button" class="ghost" onclick={() => (cutting = true)}>
              <Scissors size={18} strokeWidth={1.5} aria-hidden="true" />
              {t('montage.cut')}
            </button>
          {/if}
        </div>
        {#if cutting && task.source}
          <SoundEditor
            {base}
            title={task.title}
            original={task.source}
            saved={savedEdit}
            initial={savedEdit}
            disabled={actions.busy}
            hint={t('montage.cut_hint')}
            onsave={cut}
            onclose={() => (cutting = false)}
          />
        {/if}
      {/if}
    </div>
  {/if}

  {#if task.canManage && task.status === 'delivered' && last}
    <div class="full work">
      <div>
        <ConfirmButton
          label={t('montage.accept')}
          warning={t('montage.accept_confirm')}
          disabled={actions.busy}
          onconfirm={() => run(() => acceptMontage(task.id, last.id))}
        />
      </div>
      <label>
        {t('montage.reason')}
        <textarea rows="2" maxlength="500" bind:value={reason}></textarea>
      </label>
      <div>
        <button
          type="button"
          class="ghost"
          disabled={actions.busy || !reason.trim()}
          onclick={() => run(() => returnMontage(task.id, last.id, reason))}
        >
          {t('montage.return')}
        </button>
      </div>
    </div>
  {/if}

  {#if task.seat === 'manager' || task.seat === 'editor'}
    <section class="full comments" aria-label={t('montage.comments')}>
      <h3>{t('montage.comments')}</h3>
      {#if task.comments.length === 0}
        <p class="muted">{t('montage.no_comment')}</p>
      {/if}
      <ul class="list-plain">
        {#each [...sorted.here, ...sorted.elsewhere] as said (said.id)}
          <li class="row">
            {#if said.positionMs !== null}
              <button type="button" class="ghost" onclick={() => listen(said)}>
                {t('montage.listen_at').replace('{time}', () => duration(said.positionMs ?? 0))}
              </button>
            {/if}
            <span class="muted">
              {said.positionMs === null ? `${t('montage.general')} · ` : ''}{versionName(
                said.versionId
              )} · {said.author}
            </span>
            {#if said.mine}
              <ConfirmButton
                label={t('montage.delete_comment')}
                warning={t('montage.delete_comment_confirm')}
                disabled={actions.busy}
                onconfirm={() => run(() => removeMontageComment(task.id, said.id))}
              />
            {/if}
            <span class="full">{said.text}</span>
          </li>
        {/each}
      </ul>
      {#if task.status !== 'accepted' && target}
        <form onsubmit={comment}>
          {#if versions.length > 1}
            <div class="row filters" role="group" aria-label={t('montage.comments')}>
              {#each versions as candidate, i (candidate.id)}
                <button
                  type="button"
                  aria-pressed={candidate.id === target.id}
                  onclick={() => {
                    commented = candidate.id;
                    if (i > 0) chosenRender = candidate.id;
                  }}
                >
                  {i === 0
                    ? t('montage.source')
                    : t('montage.render_number').replace('{number}', () => String(i))}
                </button>
              {/each}
            </div>
          {/if}
          <label>
            {t('montage.comment')}
            <textarea rows="2" maxlength="1000" required bind:value={text}></textarea>
          </label>
          <label class="check">
            <input type="checkbox" bind:checked={placed} />
            {t('montage.at_position').replace('{time}', () => duration(here))}
          </label>
          <div>
            <button type="submit" disabled={actions.busy}>{t('montage.add_comment')}</button>
          </div>
        </form>
      {/if}
    </section>
  {/if}

  <div class="row full">
    {#if task.canTake}
      <button
        type="button"
        disabled={actions.busy}
        onclick={() => run(() => montageAction(task.id, 'take'))}
      >
        {t('montage.take')}
      </button>
    {/if}
    {#if task.canRelease}
      <button
        type="button"
        class="ghost"
        disabled={actions.busy}
        onclick={() => run(() => montageAction(task.id, 'release'))}
      >
        {t('montage.release')}
      </button>
    {/if}
    {#if task.canManage && task.status !== 'accepted'}
      <button type="button" class="ghost" onclick={() => (changing = !changing)}>
        {t('montage.change')}
      </button>
      <ConfirmButton
        label={t('montage.cancel')}
        warning={t('montage.cancel_confirm')}
        disabled={actions.busy}
        onconfirm={() => run(() => montageAction(task.id, 'cancel'))}
      />
    {/if}
  </div>
  {#if changing}
    <MontageOrderForm
      showId={task.showId}
      initial={{ editorId: task.editorId, instructions: task.instructions ?? '', ...task.due }}
      disabled={actions.busy}
      onsave={(order) =>
        run(async () => {
          await updateMontage(task.id, order);
          changing = false;
        }, t('montage.saved'))}
      onclose={() => (changing = false)}
    />
  {/if}
</li>

<style>
  .full {
    flex: 1 1 100%;
    min-width: 0;
  }

  .instructions {
    margin: 0;
    white-space: pre-line;
  }

  /* Brut et rendu côte à côte ; l'un sous l'autre au téléphone. */
  .sides {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(min(20rem, 100%), 1fr));
    gap: var(--space);
  }

  .sides section,
  .work,
  .comments form {
    display: grid;
    align-content: start;
    gap: 0.5rem;
    min-width: 0;
  }

  h3 {
    margin: 0;
    font-size: 1rem;
  }

  .file {
    flex-direction: row;
    align-items: center;
    gap: 0.5rem;
    flex-wrap: wrap;
  }
</style>
