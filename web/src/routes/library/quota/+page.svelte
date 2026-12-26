<script lang="ts">
  import { goto, invalidateAll } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import MusicTabs from '#lib/components/MusicTabs.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { percent } from '#lib/playlists.ts';
  import {
    daysLabel,
    deleteSlot,
    emptySlot,
    periods,
    saveSlot,
    slotFrom,
    status,
    weekdays,
    type QuotaRow
  } from '#lib/quota.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();
  const report = $derived(data.quota);
  const usual = $derived(periods(report.today));
  const slots = $derived(report.data.rows.filter((row) => row.id !== null));
  const rows = $derived(
    report.data.rows.map((row) => ({
      ...row,
      state: status(row.share, row.highShare, row.threshold)
    }))
  );

  let editing = $state<string | null>(null);
  let form = $state(emptySlot());

  const show = (from: string, to: string) =>
    goto(resolve(`/library/quota?${new URLSearchParams({ from, to })}`), { reset: false });

  const edit = (row: QuotaRow) => {
    editing = row.id;
    form = slotFrom(row);
  };

  const reset = () => {
    editing = null;
    form = emptySlot();
  };

  const save = () =>
    actions.run(async () => {
      await saveSlot(editing, $state.snapshot(form));
      reset();
      await invalidateAll();
    }, t('quota.slot_saved'));

  const remove = (id: string) =>
    actions.run(async () => {
      await deleteSlot(id);
      reset();
      await invalidateAll();
    });

  const hours = (row: QuotaRow) =>
    row.start === row.end
      ? t('quota.all_hours')
      : `${row.start.slice(0, 5)} – ${row.end.slice(0, 5)}`;

  const range = (share: number | null, high: number | null) =>
    share === null || share === high
      ? percent(share)
      : t('quota.range')
          .replace('{low}', () => percent(share))
          .replace('{high}', () => percent(high));
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('quota.heading'))}</title>
</svelte:head>

<main>
  <PageHeader title={t('quota.heading')} subtitle={t('quota.subtitle')} />
  <MusicTabs />
  <Messages {actions} />

  <form
    class="card row"
    onsubmit={(event) => {
      event.preventDefault();
      const values = new FormData(event.currentTarget);
      void show(String(values.get('from')), String(values.get('to')));
    }}
  >
    {#each ['day', 'week', 'month'] as const as period (period)}
      <button
        type="button"
        class="ghost"
        aria-pressed={report.from === usual[period].from && report.to === usual[period].to}
        onclick={() => show(usual[period].from, usual[period].to)}
      >
        {t(`quota.period_${period}`)}
      </button>
    {/each}
    <label>{t('quota.from')} <input type="date" name="from" required value={report.from} /></label>
    <label>{t('quota.to')} <input type="date" name="to" required value={report.to} /></label>
    <button>{t('quota.show')}</button>
  </form>

  {#if report.data.incomplete}
    <p class="notice warning" role="status">{t('quota.incomplete')}</p>
  {/if}
  {#if slots.length === 0}
    <p class="notice warning">{t('quota.no_slot')}</p>
  {/if}

  <div class="card scroll">
    <table>
      <thead>
        <tr>
          <th>{t('quota.slot')}</th>
          <th>{t('quota.threshold')}</th>
          <th>{t('quota.aired')}</th>
          <th>{t('quota.counts')}</th>
          <th>{t('quota.forecast')}</th>
        </tr>
      </thead>
      <tbody>
        {#each rows as row (row.id ?? '')}
          <tr>
            <td>
              <strong>{row.name ?? t('quota.whole_day')}</strong><br />
              <span class="muted">{daysLabel(row.days)} · {hours(row)}</span>
            </td>
            <td>{row.threshold === null ? t('quota.no_value') : `${row.threshold} %`}</td>
            <td>
              {range(row.share, row.highShare)}
              {#if row.state !== 'none'}
                <span
                  class={['badge', { ok: row.state === 'ok', wait: row.state === 'uncertain' }]}
                >
                  {t(`quota.status_${row.state}`)}
                </span>
              {/if}
            </td>
            <td class="muted">
              {t('quota.detail')
                .replace('{french}', () => String(row.aired.french))
                .replace('{other}', () => String(row.aired.other))
                .replace('{unknown}', () => String(row.aired.unknown))
                .replace('{instrumental}', () => String(row.aired.instrumental))}
              <br />
              {t('quota.left_out')
                .replace('{excluded}', () => String(row.excluded))
                .replace('{unidentified}', () => String(row.unidentified))}
            </td>
            <td>{range(row.forecastShare, row.forecastHighShare)}</td>
          </tr>
        {/each}
      </tbody>
    </table>
  </div>
  <p class="muted">{t('quota.help')}</p>
  {#if report.data.ignoredPlaylists.length > 0}
    <p class="muted">
      {t('quota.ignored').replace('{names}', () => report.data.ignoredPlaylists.join(', '))}
    </p>
  {/if}

  <section class="card">
    <h2>{t('quota.unknown_heading')}</h2>
    <p>
      {t('quota.unknown_rotation').replace('{count}', () => String(report.data.unknownInRotation))}
      <a href={resolve('/library?language=unknown')}>{t('quota.unknown_link')}</a>
    </p>
    {#if report.data.unknownTracks.length > 0}
      <ul>
        {#each report.data.unknownTracks as track (track.id)}
          <li>
            {track.artist} – {track.title}
            <span class="muted">
              {t('quota.plays').replace('{count}', () => String(track.plays))}
            </span>
          </li>
        {/each}
      </ul>
    {/if}
  </section>

  {#if report.canEditSlots}
    <section class="card">
      <h2>{t('quota.slots')}</h2>
      <p class="muted">{t('quota.slots_help')}</p>
      <ul class="list-plain">
        {#each slots as row (row.id)}
          <li class="row">
            <strong>{row.name}</strong>
            <span class="muted">{daysLabel(row.days)} · {hours(row)} · {row.threshold} %</span>
            <button type="button" class="ghost" onclick={() => edit(row)}>
              {t('common.edit')}
            </button>
            <ConfirmButton
              label={t('quota.slot_delete')}
              warning={t('quota.slot_delete_confirm')}
              disabled={actions.busy}
              onconfirm={() => remove(row.id!)}
            />
          </li>
        {/each}
      </ul>
      <form
        class="row"
        onsubmit={(event) => {
          event.preventDefault();
          void save();
        }}
      >
        <label>
          {t('quota.slot_name')} <input required maxlength="60" bind:value={form.name} />
        </label>
        <fieldset class="row">
          <legend>{t('slots.days')}</legend>
          {#each weekdays as key, index (key)}
            <label>
              <input
                type="checkbox"
                checked={(form.days & (1 << index)) !== 0}
                onchange={() => (form.days ^= 1 << index)}
              />
              {t(key)}
            </label>
          {/each}
        </fieldset>
        <label>{t('quota.start')} <input type="time" required bind:value={form.start} /></label>
        <label>{t('quota.end')} <input type="time" required bind:value={form.end} /></label>
        <label>
          {t('quota.threshold')}
          <input type="number" required min="1" max="100" bind:value={form.threshold} />
        </label>
        <button disabled={actions.busy || form.days === 0}>
          {t(editing ? 'common.save' : 'quota.slot_add')}
        </button>
        {#if editing}
          <button type="button" class="ghost" onclick={reset}>{t('common.cancel')}</button>
        {/if}
      </form>
    </section>
  {/if}
</main>
