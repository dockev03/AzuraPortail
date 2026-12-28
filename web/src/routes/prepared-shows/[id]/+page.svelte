<script lang="ts">
  import { goto, invalidateAll } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import ArrowDown from '@lucide/svelte/icons/arrow-down';
  import ArrowUp from '@lucide/svelte/icons/arrow-up';
  import Mic from '@lucide/svelte/icons/mic';
  import Music from '@lucide/svelte/icons/music';
  import { duration } from '#lib/audio.ts';
  import { ApiError, type VoiceMix } from '#lib/api.ts';
  import ChainEditor from '#lib/components/ChainEditor.svelte';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import TrackPicker from '#lib/components/TrackPicker.svelte';
  import { t } from '#lib/i18n/index.ts';
  import {
    addTitle,
    addVoice,
    canMove,
    canPlaceVoice,
    deletePrepared,
    isTrouble,
    moveTitle,
    neighbours,
    removeTitle,
    removeVoice,
    replaceTitle,
    rowsOf,
    setVoice,
    songLabel,
    type PreparedItem
  } from '#lib/prepared-shows.ts';
  import { shortDate } from '#lib/schedule.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();
  const list = $derived(data.list);
  const rows = $derived(rowsOf(list));
  /** Panneau ouvert sous une ligne. Ligne vide : en tête de liste. */
  let panel = $state<{ kind: 'add' | 'replace' | 'voice' | 'mix'; id: string | null }>();
  let soundId = $state('');
  let mix = $state.raw<VoiceMix | null>();
  /** Changement qui touche une voisine d’une voix : rejoué une fois confirmé. */
  let pending = $state.raw<() => Promise<void>>();

  const percent = (share: number) => `${Math.round(share * 100)} %`;
  const sound = $derived(data.sounds.find((item) => item.id === soundId));
  const open = (kind: 'add' | 'replace' | 'voice' | 'mix', id: string | null) => {
    panel = { kind, id };
    soundId = '';
    mix = undefined;
    pending = undefined;
  };
  const isOpen = (kind: string, id: string | null) => panel?.kind === kind && panel.id === id;

  async function change(action: (confirm: boolean) => Promise<void>, confirmed = false) {
    pending = undefined;
    await actions.run(async () => {
      try {
        await action(confirmed);
      } catch (cause) {
        if (cause instanceof ApiError && cause.code === 'prepared_voice_affected') {
          pending = () => change(action, true);
          return;
        }
        if (cause instanceof ApiError && cause.code === 'prepared_changed') await invalidateAll();
        throw cause;
      }
      panel = undefined;
      await invalidateAll();
      actions.status = t('prepared.saved');
    });
  }

  const remove = () =>
    actions.run(async () => {
      await deletePrepared(list.id);
      await goto(resolve('/prepared-shows'), { invalidateAll: true });
    });

  /** Sons et titres autour d’une voix, pour l’écoute. */
  function around(index: number, voice: boolean) {
    const pair = neighbours(list.items, index - (voice ? 1 : 0), index + 1);
    return pair
      ? {
          previous: { id: pair.previous.trackId!, label: songLabel(pair.previous) },
          next: { id: pair.next.trackId!, label: songLabel(pair.next) }
        }
      : null;
  }

  const indexOf = (item: PreparedItem) => list.items.indexOf(item);
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('prepared.heading'))}</title>
</svelte:head>

<main>
  <PageHeader
    title={`${shortDate(list.date)} · ${list.start.slice(11, 16)} – ${list.end.slice(11, 16)}`}
    subtitle={`${list.show ?? t('prepared.no_show')} · ${list.clock}`}
  >
    <a class="button secondary" href={resolve('/prepared-shows')}>{t('prepared.back')}</a>
  </PageHeader>
  <Messages {actions} />
  {#if isTrouble(list.state)}
    <Notice kind="warning">{t(`prepared.state_${list.state}`)}</Notice>
  {:else}
    <Notice kind="success">{t(`prepared.state_${list.state}`)}</Notice>
  {/if}
  {#if list.slotChanged && list.state !== 'hold_slot'}
    <Notice kind="warning">{t('prepared.slot_changed')}</Notice>
  {/if}
  {#if !list.editable && (list.state === 'ready' || list.state === 'waiting')}
    <Notice kind="warning">{t('prepared.locked')}</Notice>
  {/if}
  {#if pending}
    <div
      class="card entry"
      role="alertdialog"
      aria-label={t('common.confirm')}
      {@attach (node) => node.scrollIntoView({ block: 'nearest' })}
    >
      <p>{t('prepared.voice_affected')}</p>
      <div class="row">
        <button type="button" onclick={() => void pending?.()}>{t('common.confirm')}</button>
        <button type="button" class="ghost" onclick={() => (pending = undefined)}>
          {t('common.cancel')}
        </button>
      </div>
    </div>
  {/if}

  <p class="muted">
    {#if list.frenchShare !== null}
      {list.frenchHighShare !== null && list.frenchHighShare !== list.frenchShare
        ? t('prepared.french_range')
            .replace('{share}', () => percent(list.frenchShare!))
            .replace('{high}', () => percent(list.frenchHighShare!))
        : t('prepared.french').replace('{share}', () => percent(list.frenchShare!))} ·
    {/if}
    {t('prepared.estimated')}
  </p>

  {#if list.editable}
    <button type="button" class="secondary" onclick={() => open('add', null)}>
      {t('prepared.add_first')}
    </button>
    {#if isOpen('add', null)}
      <TrackPicker
        {actions}
        onpick={(trackId) =>
          void change((confirm) => addTitle(list.id, list.revision, null, trackId, confirm))}
        oncancel={() => (panel = undefined)}
      />
    {/if}
  {/if}

  <ol class="list-plain">
    {#each rows as row, position (row.item?.id ?? position)}
      {#if row.event}
        <li class="event">
          <span class="time">{row.event.at.slice(11, 16)}</span>
          <span>
            {t(`prepared.${row.event.kind}`)} : {row.event.label}
            <span class="muted">
              ({duration(row.event.durationMs)}{row.event.strict
                ? `, ${t('prepared.strict')}`
                : ''})
            </span>
            {#if row.event.kind === 'voice_track'}
              <span class="badge wait">{t('prepared.voice_track_skipped')}</span>
            {/if}
          </span>
        </li>
      {:else}
        {const item = $derived(row.item)}
        {const index = $derived(indexOf(item))}
        <li class={['card', 'entry', { voice: item.kind === 'voice' }]}>
          <div class="row head">
            <span class="time">{item.at.slice(11, 16)}</span>
            {#if item.kind === 'voice'}
              <Mic size={18} strokeWidth={1.5} aria-hidden="true" />
              <strong>
                {t('prepared.voice_label').replace('{title}', () => item.title ?? '')}
              </strong>
            {:else}
              <Music size={18} strokeWidth={1.5} aria-hidden="true" />
              {#if item.gap}
                <span class="muted">{t('prepared.gap')}</span>
              {:else}
                <strong>{songLabel(item)}</strong>
              {/if}
            {/if}
            <span class="muted time">{item.durationMs ? duration(item.durationMs) : ''}</span>
            {#if item.reserve}<span class="muted">{t('prepared.reserve')}</span>{/if}
            {#if item.manual}<span class="muted">{t('prepared.manual')}</span>{/if}
            {#if item.state}
              <span
                class={[
                  'badge',
                  {
                    ok: item.state === 'aired',
                    wait: item.state === 'partial' || item.state === 'missed'
                  }
                ]}
              >
                {t(`prepared.item_${item.state}`)}
              </span>
            {/if}
          </div>
          {#each item.warnings as warning (warning)}
            <Notice kind="warning">{t(`prepared.warning_${warning}`)}</Notice>
          {/each}

          {#if list.editable}
            <div class="row">
              {#if item.kind === 'voice'}
                <button type="button" class="ghost" onclick={() => open('mix', item.id)}>
                  {t('prepared.voice_adjust')}
                </button>
                <ConfirmButton
                  label={t('prepared.remove')}
                  warning={t('prepared.voice_remove_confirm')}
                  disabled={actions.busy}
                  onconfirm={() => void change(() => removeVoice(list.id, list.revision, item.id))}
                />
              {:else}
                {#each [-1, 1] as const as step (step)}
                  <button
                    type="button"
                    class="ghost"
                    aria-label={t(step < 0 ? 'prepared.up' : 'prepared.down')}
                    title={t(step < 0 ? 'prepared.up' : 'prepared.down')}
                    disabled={actions.busy || !canMove(list.items, item.id, step)}
                    onclick={() =>
                      void change((confirm) =>
                        moveTitle(list.id, list.revision, item.id, step, confirm)
                      )}
                  >
                    {#if step < 0}
                      <ArrowUp size={18} strokeWidth={1.5} aria-hidden="true" />
                    {:else}
                      <ArrowDown size={18} strokeWidth={1.5} aria-hidden="true" />
                    {/if}
                  </button>
                {/each}
                <button type="button" class="ghost" onclick={() => open('replace', item.id)}>
                  {t('prepared.replace')}
                </button>
                <button type="button" class="ghost" onclick={() => open('add', item.id)}>
                  {t('prepared.add_after')}
                </button>
                {#if canPlaceVoice(list.items, index)}
                  <button type="button" class="ghost" onclick={() => open('voice', item.id)}>
                    {t('prepared.voice_add')}
                  </button>
                {/if}
                <button
                  type="button"
                  class="ghost"
                  disabled={actions.busy}
                  onclick={() =>
                    void change((confirm) => removeTitle(list.id, list.revision, item.id, confirm))}
                >
                  {t('prepared.remove')}
                </button>
              {/if}
            </div>

            {#if isOpen('add', item.id) || isOpen('replace', item.id)}
              <TrackPicker
                {actions}
                onpick={(trackId) =>
                  void change((confirm) =>
                    panel?.kind === 'replace'
                      ? replaceTitle(list.id, list.revision, item.id, trackId, confirm)
                      : addTitle(list.id, list.revision, item.id, trackId, confirm)
                  )}
                oncancel={() => (panel = undefined)}
              />
            {:else if isOpen('voice', item.id)}
              {const songs = $derived(around(index, false))}
              {#if data.sounds.length && songs}
                <label>
                  {t('prepared.voice_sound')}
                  <select bind:value={soundId} onchange={() => (mix = undefined)}>
                    <option value="">{t('voice_track.choose')}</option>
                    {#each data.sounds as option (option.id)}
                      <option value={option.id}>{option.title}</option>
                    {/each}
                  </select>
                </label>
                {#if sound?.versionId}
                  {#key sound.versionId}
                    <ChainEditor
                      {soundId}
                      version={sound.versions.find((v) => v.id === sound.versionId)!}
                      previous={songs.previous}
                      next={songs.next}
                      bind:mix
                    />
                  {/key}
                {/if}
                <div class="row">
                  <button
                    type="button"
                    disabled={actions.busy || !soundId || mix === undefined}
                    onclick={() =>
                      void change(() =>
                        addVoice(list.id, list.revision, item.id, soundId, mix ?? null)
                      )}
                  >
                    {t('prepared.voice_save')}
                  </button>
                  <button type="button" class="ghost" onclick={() => (panel = undefined)}>
                    {t('common.cancel')}
                  </button>
                </div>
              {:else}
                <p class="muted">{t('prepared.voice_none')}</p>
              {/if}
            {:else if isOpen('mix', item.id)}
              {const songs = $derived(around(index, true))}
              {#if songs && item.soundId && item.versionId}
                <ChainEditor
                  soundId={item.soundId}
                  version={{ id: item.versionId, durationMs: item.durationMs }}
                  previous={songs.previous}
                  next={songs.next}
                  saved={item.mix}
                  bind:mix
                />
                <div class="row">
                  <button
                    type="button"
                    disabled={actions.busy || mix === undefined}
                    onclick={() =>
                      void change(() => setVoice(list.id, list.revision, item.id, mix ?? null))}
                  >
                    {t('prepared.voice_save')}
                  </button>
                  <button type="button" class="ghost" onclick={() => (panel = undefined)}>
                    {t('common.cancel')}
                  </button>
                </div>
              {/if}
            {/if}
          {/if}
        </li>
      {/if}
    {/each}
  </ol>

  <ConfirmButton
    label={t('prepared.delete')}
    warning={t('prepared.delete_confirm')}
    disabled={actions.busy}
    onconfirm={() => void remove()}
  />
</main>

<style>
  .head {
    align-items: center;
  }

  .time {
    font-variant-numeric: tabular-nums;
  }

  .voice {
    margin-inline-start: 1.5rem;
    background: var(--color-primary-soft);
  }

  .event {
    display: flex;
    gap: 0.75rem;
    padding: 0.25rem 1rem;
  }

  .entry {
    display: flex;
    flex-direction: column;
    align-items: stretch;
    gap: 0.75rem;
  }
</style>
