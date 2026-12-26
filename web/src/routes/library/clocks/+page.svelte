<script lang="ts">
  import { invalidateAll } from '$app/navigation';
  import { page } from '$app/state';
  import {
    deleteClock,
    maxOtherMinutes,
    maxTitleMinutes,
    previewClock,
    saveClock,
    saveRest,
    saveRules,
    type Clock,
    type Pick
  } from '#lib/clocks.ts';
  import ClockForm from '#lib/components/ClockForm.svelte';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import MusicTabs from '#lib/components/MusicTabs.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import PickList from '#lib/components/PickList.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();
  const canWrite = $derived(data.clocks.canWrite);
  // Copie de saisie, refaite à chaque relecture.
  const rules = $derived.by(() => {
    const fields = $state({ ...data.clocks.rules });
    return fields;
  });

  /** Heure type ouverte ; « new » : nouvelle. */
  let editing = $state.raw<Clock | 'new'>();
  const opened = $derived(editing === 'new' ? undefined : editing);
  let tried = $state.raw<{ id: string; picks: Pick[] }>();

  const change = (action: () => Promise<void>, done = t('clocks.saved')) =>
    actions.run(async () => {
      await action();
      editing = undefined;
      tried = undefined;
      await invalidateAll();
    }, done);

  const summary = (clock: Clock) =>
    clock.slots
      .map(
        (id) =>
          data.categories.find((category) => category.id === id)?.name ?? t('clocks.lost_category')
      )
      .join(' · ');
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('clocks.heading'))}</title>
</svelte:head>

<main>
  <PageHeader title={t('clocks.heading')} subtitle={t('clocks.subtitle')}>
    {#if canWrite && !editing && data.categories.length > 0}
      <button type="button" onclick={() => (editing = 'new')}>{t('clocks.add')}</button>
    {/if}
  </PageHeader>
  <MusicTabs />
  <Messages {actions} />

  {#if editing}
    {#key opened?.id}
      <ClockForm
        clock={opened}
        categories={data.categories}
        busy={actions.busy}
        onsave={(name, slots) => change(() => saveClock(opened?.id ?? null, name, slots))}
        oncancel={() => (editing = undefined)}
      />
    {/key}
  {/if}

  {#if data.categories.length === 0}
    <p class="notice warning">{t('clocks.no_category')}</p>
  {:else if data.clocks.clocks.length === 0}
    <Empty text={t('clocks.empty')} />
  {/if}

  {#each data.clocks.clocks as clock (clock.id)}
    <section class="card">
      <h2>{clock.name}</h2>
      <p>{summary(clock)}</p>
      {#if clock.slots.includes(null)}
        <p class="notice warning">{t('clocks.lost_category_help')}</p>
      {/if}
      <p class="muted">{t(clock.inUse ? 'clocks.in_use' : 'clocks.not_used')}</p>
      <div class="row">
        <button
          type="button"
          class="ghost"
          disabled={actions.busy}
          onclick={() =>
            actions.run(async () => {
              tried = { id: clock.id, picks: await previewClock(clock.id) };
            })}
        >
          {t('clocks.try')}
        </button>
        {#if canWrite}
          <button type="button" class="ghost" onclick={() => (editing = clock)}>
            {t('common.edit')}
          </button>
          {#if !clock.inUse}
            <ConfirmButton
              label={t('clocks.delete')}
              warning={t('clocks.delete_confirm')}
              disabled={actions.busy}
              onconfirm={() => change(() => deleteClock(clock.id), t('clocks.deleted'))}
            />
          {/if}
        {/if}
      </div>
      {#if tried?.id === clock.id}
        <h3>{t('clocks.try_heading')}</h3>
        <p class="muted">{t('clocks.try_help')}</p>
        <PickList picks={tried.picks} />
      {/if}
    </section>
  {/each}

  <section class="card">
    <h2>{t('clocks.rules')}</h2>
    <p class="muted">{t('clocks.rules_help')}</p>
    <form
      onsubmit={(event) => {
        event.preventDefault();
        void change(() => saveRules($state.snapshot(rules)));
      }}
    >
      <fieldset class="row" disabled={!canWrite}>
        <legend>{t('clocks.rules_station')}</legend>
        <label>
          {t('clocks.rule_title')}
          <input
            type="number"
            required
            min="0"
            max={maxTitleMinutes}
            bind:value={rules.titleMinutes}
          />
        </label>
        <label>
          {t('clocks.rule_artist')}
          <input
            type="number"
            required
            min="0"
            max={maxOtherMinutes}
            bind:value={rules.artistMinutes}
          />
        </label>
        <label>
          {t('clocks.rule_album')}
          <input
            type="number"
            required
            min="0"
            max={maxOtherMinutes}
            bind:value={rules.albumMinutes}
          />
        </label>
        {#if canWrite}<button disabled={actions.busy}>{t('common.save')}</button>{/if}
      </fieldset>
    </form>

    {#if data.categories.length > 0}
      <h3>{t('clocks.rules_category')}</h3>
      <p class="muted">{t('clocks.rules_category_help')}</p>
      <div class="scroll">
        <table>
          <thead>
            <tr>
              <th>{t('library.category')}</th>
              <th>{t('clocks.rule_title')}</th>
            </tr>
          </thead>
          <tbody>
            {#each data.categories as category (category.id)}
              <tr>
                <td>
                  {category.name}
                  {#if category.excludedFromQuota}
                    <span class="muted">{t('clocks.dressing')}</span>
                  {/if}
                </td>
                <td>
                  <input
                    type="number"
                    min="0"
                    max={maxTitleMinutes}
                    aria-label={`${t('clocks.rule_title')} : ${category.name}`}
                    placeholder={String(data.clocks.rules.titleMinutes)}
                    disabled={!canWrite || actions.busy}
                    value={category.titleRestMinutes}
                    onchange={(event) => {
                      const input = event.currentTarget;
                      if (!input.reportValidity()) return;
                      void change(() =>
                        saveRest(category.id, input.value === '' ? null : Number(input.value))
                      );
                    }}
                  />
                </td>
              </tr>
            {/each}
          </tbody>
        </table>
      </div>
    {/if}
  </section>
</main>
