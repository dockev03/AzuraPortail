<script lang="ts">
  import Pencil from '@lucide/svelte/icons/pencil';
  import Plus from '@lucide/svelte/icons/plus';
  import { invalidateAll } from '$app/navigation';
  import { page } from '$app/state';
  import { isValidScreen, screenOf, usableJingles } from '#lib/adbreaks.ts';
  import {
    ApiError,
    chooseJingleVersion,
    editSound,
    deleteAdBreak,
    deleteJingle,
    saveAdBreak,
    type AdBreak,
    type AdBreakSheet
  } from '#lib/api.ts';
  import AdDayPlan from '#lib/components/AdDayPlan.svelte';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import SoundVersions from '#lib/components/SoundVersions.svelte';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import { WEEK } from '#lib/schedule.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';
  import { uploadSound } from '#lib/upload.ts';

  let { data } = $props();
  const actions = new Actions();
  const ready = $derived(usableJingles(data.jingles));

  let form = $state<AdBreakSheet & { id: string | null }>();
  let percent = $state<number>();
  let failure = $state('');

  const act = (action: () => Promise<unknown>, done = '') =>
    actions.run(async () => {
      try {
        await action();
      } finally {
        await invalidateAll();
      }
    }, done);

  const edit = (screen?: AdBreak) =>
    (form = { id: screen?.id ?? null, ...screenOf(screen, ready[0]?.id) });

  const save = () =>
    actions.run(async () => {
      const { id, ...sheet } = form!;
      await saveAdBreak(id, sheet);
      form = undefined;
      await invalidateAll();
    }, t('ad_breaks.saved'));

  const title = (id: string) => data.jingles.find((jingle) => jingle.id === id)?.title ?? '?';

  async function add(file: File | undefined) {
    if (!file) return;
    failure = '';
    percent = 0;
    try {
      await uploadSound({ jingle: true }, file, {
        progress: (ratio) => (percent = Math.floor(ratio * 100))
      });
      await invalidateAll();
    } catch (cause) {
      failure = cause instanceof ApiError ? cause.message : errorMessage(undefined);
    }
    percent = undefined;
  }

  // La vérification et le placement se font en arrière-plan : on relit tant que ce n’est pas fini.
  $effect(() => {
    const waiting = data.jingles.some(
      (jingle) => jingle.status === 'processing' || jingle.editStatus === 'rendering'
    );
    if (!waiting && !data.plan.isPending) return;
    const timer = setTimeout(() => void invalidateAll(), 3000);
    return () => clearTimeout(timer);
  });
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('ad_breaks.heading'))}</title>
</svelte:head>

<main>
  <PageHeader
    title={t('ad_breaks.heading')}
    subtitle={t('ad_breaks.summary').replace('{count}', () => String(data.screens.length))}
  >
    {#if data.canEdit}
      <button type="button" disabled={ready.length === 0} onclick={() => edit()}>
        <Plus size={18} strokeWidth={1.5} aria-hidden="true" />
        {t('ad_breaks.add')}
      </button>
    {/if}
  </PageHeader>

  <Messages {actions} />

  {#if ready.length === 0}
    <Notice kind="warning">{t('ad_breaks.need_jingle')}</Notice>
  {/if}

  {#if form}
    <form
      class="card"
      onsubmit={(event) => {
        event.preventDefault();
        void save();
      }}
    >
      <h2>{t(form.id ? 'ad_breaks.edit' : 'ad_breaks.add')}</h2>
      <div class="row">
        <label>
          {t('ad_breaks.name')} <input required maxlength="200" bind:value={form.name} />
        </label>
        <label>{t('ad_breaks.time')} <input type="time" required bind:value={form.time} /></label>
        <label>
          {t('ad_breaks.mode')}
          <select bind:value={form.mode}>
            <option value="soft">{t('ad_breaks.mode_soft')}</option>
            <option value="strict">{t('ad_breaks.mode_strict')}</option>
          </select>
        </label>
        <label>
          {t('ad_breaks.tolerance')}
          <input type="number" required min="0" max="60" bind:value={form.toleranceMinutes} />
        </label>
        <label>
          {t('ad_breaks.max_seconds')}
          <input type="number" required min="10" max="1800" bind:value={form.maxSeconds} />
        </label>
      </div>
      <fieldset>
        <legend>{t('campaigns.days')}</legend>
        <div class="row">
          {#each WEEK as value (value)}
            <label class="check">
              <input type="checkbox" {value} bind:group={form.days} />
              {t(`schedule.${value}`)}
            </label>
          {/each}
        </div>
      </fieldset>
      <div class="row">
        <label>
          {t('ad_breaks.opening')}
          <select required bind:value={form.openingJingleId}>
            {#each ready as jingle (jingle.id)}
              <option value={jingle.id}>{jingle.title}</option>
            {/each}
          </select>
        </label>
        <label>
          {t('ad_breaks.closing')}
          <select required bind:value={form.closingJingleId}>
            {#each ready as jingle (jingle.id)}
              <option value={jingle.id}>{jingle.title}</option>
            {/each}
          </select>
        </label>
        <label class="check">
          <input type="checkbox" bind:checked={form.isActive} />
          {t('ad_breaks.active')}
        </label>
      </div>
      <div class="row">
        <button disabled={actions.busy || !isValidScreen(form)}>{t('common.save')}</button>
        <button type="button" class="ghost" onclick={() => (form = undefined)}>
          {t('common.cancel')}
        </button>
      </div>
    </form>
  {/if}

  {#if data.screens.length === 0}
    <Empty text={t('ad_breaks.empty')} />
  {:else}
    <ul class="list-plain">
      {#each data.screens as screen (screen.id)}
        <li class="card row">
          <strong>{screen.time.slice(0, 5)} · {screen.name}</strong>
          {#if !screen.isActive}
            <span class="badge wait">{t('ad_breaks.inactive')}</span>
          {/if}
          <span>{screen.days.map((value) => t(`schedule.${value}`)).join(', ')}</span>
          <span class="muted">
            {t('ad_breaks.details')
              .replace('{seconds}', () => String(screen.maxSeconds))
              .replace('{tolerance}', () => String(screen.toleranceMinutes))
              .replace('{opening}', () => title(screen.openingJingleId))
              .replace('{closing}', () => title(screen.closingJingleId))}
          </span>
          {#if data.canEdit}
            <button type="button" class="ghost" onclick={() => edit(screen)}>
              <Pencil size={16} strokeWidth={1.5} aria-hidden="true" />
              {t('common.edit')}
            </button>
            <ConfirmButton
              label={t('ad_breaks.delete')}
              warning={t('ad_breaks.delete_confirm')}
              disabled={actions.busy}
              onconfirm={() => act(() => deleteAdBreak(screen.id))}
            />
          {/if}
        </li>
      {/each}
    </ul>
  {/if}

  <AdDayPlan plan={data.plan} canEdit={data.canEdit} />

  <h2>{t('jingles.heading')}</h2>
  {#if data.canEdit}
    <div class="card">
      <label>
        {t('jingles.add')}
        <input
          type="file"
          accept="audio/*,.mp3,.wav,.flac,.aac,.ogg"
          disabled={percent !== undefined}
          onchange={(event) => {
            void add(event.currentTarget.files?.[0]);
            event.currentTarget.value = '';
          }}
        />
        <small class="muted">{t('sounds.formats')}</small>
      </label>
      {#if percent !== undefined}
        <progress max="100" value={percent}></progress>
      {/if}
      {#if failure}
        <Notice kind="error">{failure}</Notice>
      {/if}
    </div>
  {/if}

  {#if data.jingles.length === 0}
    <Empty text={t('jingles.empty')} />
  {:else}
    <ul class="list-plain">
      {#each data.jingles as jingle (jingle.id)}
        <li class="card row">
          <strong>{jingle.title}</strong>
          {#if jingle.status === 'processing'}
            <span class="badge wait" role="status">{t('sounds.processing')}</span>
          {:else if jingle.status === 'rejected'}
            <Notice kind="error">{t(`sounds.rejected_${jingle.rejection ?? 'not_audio'}`)}</Notice>
          {:else}
            <SoundVersions
              sound={{ ...jingle, canEdit: data.canEdit }}
              base="/api/jingles/{jingle.id}"
              disabled={actions.busy}
              onchoose={(versionId) => act(() => chooseJingleVersion(jingle.id, versionId))}
              onedit={(edit) => act(() => editSound(`/api/jingles/${jingle.id}`, edit))}
            />
          {/if}
          {#if data.canEdit && !jingle.inUse}
            <ConfirmButton
              label={t('jingles.delete')}
              warning={t('jingles.delete_confirm')}
              disabled={actions.busy}
              onconfirm={() => act(() => deleteJingle(jingle.id))}
            />
          {/if}
        </li>
      {/each}
    </ul>
  {/if}
</main>

<style>
  fieldset {
    margin: 0 0 0.75rem;
    padding: 0.75rem;
    border: 1px solid var(--text-muted);
    border-radius: var(--radius-block);
  }
</style>
