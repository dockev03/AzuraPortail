<script lang="ts">
  import Upload from '@lucide/svelte/icons/upload';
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
  }

  let queue = $state<Pending[]>([]);
  let sending = false;
  let over = $state(false);

  function add(files: FileList | null | undefined) {
    if (!showId) return;
    for (const file of files ?? []) queue.push({ showId, file, percent: 0, error: '' });
    void send();
  }

  // Un fichier à la fois : sur un téléphone, deux envois se gênent.
  async function send() {
    if (sending) return;
    sending = true;
    let item: Pending | undefined;
    while ((item = queue.find((candidate) => !candidate.error))) {
      const current = item;
      try {
        await uploadSound({ showId: current.showId }, current.file, {
          progress: (ratio) => (current.percent = Math.floor(ratio * 100))
        });
        queue.splice(queue.indexOf(current), 1);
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
  {:else}
    <div class="card">
      <label>
        {t('sounds.show')}
        <select value={showId} onchange={(event) => (chosen = event.currentTarget.value)}>
          {#each targets as show (show.id)}
            <option value={show.id}>{show.name}</option>
          {/each}
        </select>
      </label>
      <label
        class={['drop', { over }]}
        ondragover={(event) => {
          event.preventDefault();
          over = true;
        }}
        ondragleave={() => (over = false)}
        ondrop={(event) => {
          event.preventDefault();
          over = false;
          add(event.dataTransfer?.files);
        }}
      >
        <Upload size={28} strokeWidth={1.5} aria-hidden="true" />
        <strong>{t('sounds.drop')}</strong>
        <span>{t('sounds.choose')}</span>
        <input
          type="file"
          multiple
          accept="audio/*,.mp3,.wav,.flac,.aac,.ogg"
          onchange={(event) => {
            add(event.currentTarget.files);
            event.currentTarget.value = '';
          }}
        />
        <small class="muted">{t('sounds.formats')}</small>
      </label>
    </div>
    <Recorder accountId={data.accountId} {showId} shows={targets} onsent={invalidateAll} />
  {/if}

  {#if queue.length > 0}
    <ul class="list-plain">
      {#each queue as item, index (item)}
        <li class="card">
          {#if item.error}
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
            <span role="status">
              {t('sounds.uploading')
                .replace('{name}', () => item.file.name)
                .replace('{percent}', () => String(item.percent))}
            </span>
            <progress max="100" value={item.percent}></progress>
          {/if}
        </li>
      {/each}
    </ul>
  {/if}

  {#if data.sounds.length === 0}
    <Empty text={t('sounds.empty')} />
  {:else}
    <ul class="list-plain">
      {#each data.sounds as sound (sound.id)}
        <li class="card row">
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
  .drop {
    align-items: center;
    gap: 0.25rem;
    margin-top: var(--space);
    padding: var(--space);
    border: 2px dashed var(--text-muted);
    border-radius: var(--radius-block);
    text-align: center;
  }

  .drop.over {
    border-color: var(--color-primary-strong);
    background: var(--color-primary-soft);
  }

  progress {
    display: block;
    width: 100%;
    accent-color: var(--color-primary-strong);
  }

  .end {
    margin-inline-start: auto;
  }
</style>
