<script lang="ts">
  import FilePicker from '#lib/components/FilePicker.svelte';
  import AudioLines from '@lucide/svelte/icons/audio-lines';
  import CircleCheck from '@lucide/svelte/icons/circle-check';
  import { invalidateAll } from '$app/navigation';
  import { page } from '$app/state';
  import {
    ApiError,
    chooseVersion,
    deleteSound,
    editSound,
    requestMontage,
    setExpiry,
    type LocalTime,
    type MontageOrder,
    type Sound
  } from '#lib/api.ts';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import ExpiryEditor from '#lib/components/ExpiryEditor.svelte';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import MontageOrderForm from '#lib/components/MontageOrderForm.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import Recorder from '#lib/components/Recorder.svelte';
  import SoundVersions from '#lib/components/SoundVersions.svelte';
  import type { SoundEdit } from '#lib/edits.ts';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import { fileSize } from '#lib/files.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';
  import { uploadSound } from '#lib/upload.ts';

  let { data } = $props();
  const actions = new Actions();

  // Les chroniques d'abord : ce sont elles qui reçoivent le plus de dépôts.
  const targets = $derived(
    data.shows
      .filter((show) => show.canDeposit)
      .toSorted((a, b) => Number(b.kind === 'segment') - Number(a.kind === 'segment'))
  );
  let chosen = $state('');
  const showId = $derived(targets.some((s) => s.id === chosen) ? chosen : (targets[0]?.id ?? ''));
  const showName = (id: string | null) => data.shows.find((s) => s.id === id)?.name ?? '';

  interface Pending {
    showId: string;
    file: File;
    percent: number;
    error: string;
    done: boolean;
  }

  let queue = $state<Pending[]>([]);
  let sending = false;

  function add(files: FileList | null | undefined) {
    if (!showId) return;
    // Les envois finis de la fois d'avant s'effacent.
    queue = queue.filter((item) => !item.done);
    for (const file of files ?? []) {
      queue.push({ showId, file, percent: 0, error: '', done: false });
    }
    void send();
  }

  // Un fichier à la fois : sur un téléphone, deux envois se gênent.
  async function send() {
    if (sending) return;
    sending = true;
    let item: Pending | undefined;
    while ((item = queue.find((candidate) => !candidate.error && !candidate.done))) {
      const current = item;
      try {
        await uploadSound({ showId: current.showId }, current.file, {
          progress: (ratio) => (current.percent = Math.floor(ratio * 100))
        });
        current.done = true;
        await invalidateAll();
      } catch (cause) {
        current.error = cause instanceof ApiError ? cause.message : errorMessage(undefined);
      }
    }
    sending = false;
  }

  const resume = (item: Pending) => {
    item.error = '';
    void send();
  };

  const remove = (sound: Sound) =>
    actions.run(async () => {
      await deleteSound(sound.id);
      await invalidateAll();
    });

  const choose = (sound: Sound, versionId: string) =>
    actions.run(async () => {
      await chooseVersion(sound.id, versionId);
      await invalidateAll();
    });

  const cut = (sound: Sound, edit: SoundEdit) =>
    actions.run(async () => {
      await editSound(`/api/sounds/${sound.id}`, edit);
      await invalidateAll();
    });

  /** Son dont on remplit la demande de montage. */
  let confiding = $state<string>();
  const confide = (sound: Sound, order: MontageOrder) =>
    actions.run(async () => {
      await requestMontage(sound.id, order);
      confiding = undefined;
    }, t('montage.confided'));

  const expire = (sound: Sound, expiry: LocalTime | null) =>
    actions.run(async () => {
      await setExpiry(sound.id, expiry);
      await invalidateAll();
    }, t('sounds.expiry_saved'));

  // La vérification se fait en arrière-plan : on relit tant qu'un son l'attend.
  $effect(() => {
    if (!data.sounds.some((s) => s.status === 'processing' || s.editStatus === 'rendering')) return;
    const timer = setTimeout(() => void invalidateAll(), 3000);
    return () => clearTimeout(timer);
  });

  // À l'heure de la station, pas à celle du navigateur.
  const date = $derived(
    new Intl.DateTimeFormat('fr-FR', {
      dateStyle: 'short',
      timeStyle: 'short',
      timeZone: page.data.branding.timeZone ?? undefined
    })
  );
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('sounds.heading'))}</title>
</svelte:head>

<main>
  <PageHeader
    title={t('sounds.heading')}
    subtitle={t('sounds.summary').replace('{count}', () => String(data.sounds.length))}
  />

  <Messages {actions} />

  {#if targets.length === 0}
    <Notice kind="warning">{t('sounds.no_show')}</Notice>
  {/if}

  <div class={['deposit', { busy: queue.length > 0 }]}>
    {#if targets.length > 0}
      <div class="card">
        <label>
          {t('sounds.show')}
          <select value={showId} onchange={(event) => (chosen = event.currentTarget.value)}>
            {#each targets as show (show.id)}
              <option value={show.id}>{show.name}</option>
            {/each}
          </select>
        </label>
        <div class="picker">
          <FilePicker
            multiple
            silent
            label={t('sounds.drop')}
            hint={t('sounds.formats')}
            accept="audio/*,.mp3,.wav,.flac,.aac,.ogg"
            onchange={(input) => {
              add(input.files);
              input.value = '';
            }}
          />
        </div>
      </div>
    {/if}

    {#if queue.length > 0}
      <section class="card">
        <h2>{t('sounds.queue')}</h2>
        <ul class="list-plain">
          {#each queue as item, index (item)}
            <li class="sending">
              <strong class="name">{item.file.name}</strong>
              <span class="muted">{fileSize(item.file.size)}</span>
              {#if item.done}
                <span class="badge ok sent" role="status">
                  <CircleCheck size={18} aria-hidden="true" />
                  {t('sounds.done')}
                </span>
              {:else if item.error}
                <Notice kind="error">
                  {t('sounds.interrupted').replace('{name}', () => item.file.name)}
                  {item.error}
                </Notice>
                <div class="row">
                  <button type="button" onclick={() => resume(item)}>{t('sounds.resume')}</button>
                  <button type="button" class="ghost" onclick={() => queue.splice(index, 1)}>
                    {t('sounds.abandon')}
                  </button>
                </div>
              {:else}
                <progress
                  max="100"
                  value={item.percent}
                  aria-label={t('sounds.uploading')
                    .replace('{name}', () => item.file.name)
                    .replace('{percent}', () => String(item.percent))}
                ></progress>
                <span class="percent">{item.percent} %</span>
              {/if}
            </li>
          {/each}
        </ul>
      </section>
    {/if}
  </div>

  {#if targets.length > 0}
    <Recorder accountId={data.accountId} {showId} shows={targets} onsent={invalidateAll} />
  {/if}

  {#if data.sounds.length === 0}
    <Empty text={t('sounds.empty')} />
  {:else}
    <ul class="list-plain">
      {#each data.sounds as sound (sound.id)}
        <li class="card row">
          <span class="avatar" aria-hidden="true">
            <AudioLines size={20} strokeWidth={1.5} />
          </span>
          <strong>{sound.title}</strong>
          <span class="badge">{showName(sound.showId)}</span>
          <span class="muted">{sound.owner} · {date.format(new Date(sound.createdAt))}</span>
          {#if sound.status === 'processing'}
            <span class="badge wait" role="status">{t('sounds.processing')}</span>
          {/if}
          {#if sound.isExpired}
            <span class="badge wait">{t('sounds.expired')}</span>
          {/if}
          {#if sound.canEdit}
            <span class="end">
              <ConfirmButton
                label={t('sounds.delete')}
                warning={t('sounds.delete_confirm')}
                disabled={actions.busy}
                onconfirm={() => remove(sound)}
              />
            </span>
          {/if}
          <ExpiryEditor
            {sound}
            disabled={actions.busy}
            onsave={(expiry) => expire(sound, expiry)}
          />
          {#if sound.status === 'ready'}
            <SoundVersions
              {sound}
              disabled={actions.busy}
              onchoose={(versionId) => choose(sound, versionId)}
              onedit={(edit) => cut(sound, edit)}
              error={actions.error}
            />
            {#if sound.canEdit && sound.showId}
              {#if confiding === sound.id}
                <MontageOrderForm
                  showId={sound.showId}
                  disabled={actions.busy}
                  onsave={(order) => confide(sound, order)}
                  onclose={() => (confiding = undefined)}
                />
              {:else}
                <button type="button" class="ghost" onclick={() => (confiding = sound.id)}>
                  {t('montage.confide')}
                </button>
              {/if}
            {/if}
          {:else if sound.status === 'rejected'}
            <Notice kind="error">{t(`sounds.rejected_${sound.rejection ?? 'not_audio'}`)}</Notice>
          {/if}
        </li>
      {/each}
    </ul>
  {/if}
</main>

<style>
  .deposit {
    display: grid;
    gap: var(--space);
    margin-block: var(--space);
  }

  .deposit > * {
    min-width: 0;
    margin: 0;
  }

  @media (min-width: 70rem) {
    .deposit.busy {
      grid-template-columns: 2fr 3fr;
      align-items: start;
    }
  }

  .picker {
    margin-top: var(--space);
  }

  .sending {
    display: grid;
    grid-template-columns: minmax(0, 1fr) auto;
    align-items: center;
    gap: 0.25rem 0.75rem;
    padding-bottom: 0.75rem;
    border-bottom: 1px solid var(--surface-2);
  }

  .name {
    overflow-wrap: anywhere;
  }

  .sending :global(.notice),
  .sending .row {
    grid-column: 1 / -1;
  }

  /* L'envoi terminé : la pastille rebondit. */
  .sent {
    grid-column: 2;
    animation: success 600ms cubic-bezier(0.2, 1.8, 0.4, 1);
  }

  @keyframes success {
    from {
      opacity: 0;
      transform: scale(0.4);
    }
  }

  progress {
    appearance: none;
    width: 100%;
    height: 8px;
    overflow: hidden;
    border: none;
    border-radius: 999px;
    background: var(--surface-2);
  }

  progress::-webkit-progress-bar {
    background: var(--surface-2);
  }

  progress::-webkit-progress-value {
    border-radius: 999px;
    background: var(--color-primary-strong);
    transition: width 300ms ease;
  }

  progress::-moz-progress-bar {
    border-radius: 999px;
    background: var(--color-primary-strong);
  }

  .percent {
    font-variant-numeric: tabular-nums;
  }

  .avatar {
    display: grid;
    place-items: center;
    width: 40px;
    height: 40px;
    border-radius: 50%;
    background: var(--color-primary-soft);
    color: var(--color-accent-text);
  }

  .end {
    margin-inline-start: auto;
  }
</style>
