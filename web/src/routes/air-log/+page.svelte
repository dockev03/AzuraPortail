<script lang="ts">
  import { goto, invalidateAll } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import AirLogFormatEditor from '#lib/components/AirLogFormatEditor.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import {
    clockTime,
    dayOf,
    deleteFormat,
    fieldKey,
    logQuery,
    saveFormat,
    shortDuration,
    type AirLogFormat
  } from '#lib/statistics.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();
  const log = $derived(data.log);

  let chosen = $state('');
  const format = $derived(log.formats.find((f) => (f.id ?? '') === chosen) ?? log.formats[0]!);
  const download = $derived(
    `/api/airlog/csv?${logQuery({ from: log.from, to: log.to, dressing: data.dressing })}` +
      (format.id ? `&format=${format.id}` : '')
  );

  const show = (from: string, to: string, dressing: boolean) =>
    goto(resolve(`/air-log?${logQuery({ from, to, dressing })}`), { reset: false });

  const save = (edited: AirLogFormat) =>
    actions.run(async () => {
      const created = await saveFormat(edited);
      await invalidateAll();
      chosen = created?.id ?? edited.id ?? '';
    }, t('airlog.format_saved'));

  const remove = (id: string) =>
    actions.run(async () => {
      await deleteFormat(id);
      chosen = '';
      await invalidateAll();
    });
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('airlog.heading'))}</title>
</svelte:head>

<main>
  <PageHeader title={t('airlog.heading')} subtitle={t('airlog.subtitle')} />
  <Messages {actions} />

  <form
    class="card row"
    onsubmit={(event) => {
      event.preventDefault();
      const values = new FormData(event.currentTarget);
      void show(String(values.get('from')), String(values.get('to')), values.has('dressing'));
    }}
  >
    <label>{t('quota.from')} <input type="date" name="from" required value={log.from} /></label>
    <label>{t('quota.to')} <input type="date" name="to" required value={log.to} /></label>
    <label>
      <input type="checkbox" name="dressing" checked={data.dressing} />
      {t('airlog.dressing')}
    </label>
    <button>{t('quota.show')}</button>
  </form>

  <section class="card">
    <h2>{t('airlog.check')}</h2>
    {#if log.gaps.length === 0 && log.incompleteTotal === 0}
      <p>{t('airlog.complete')}</p>
    {/if}
    {#if log.gaps.length > 0}
      <p class="notice warning" role="status">{t('airlog.gaps')}</p>
      <ul>
        {#each log.gaps as gap (`${gap.kind}|${gap.start}`)}
          <li>
            {t(`airlog.gap_${gap.kind}`)} : {dayOf(gap.start)}
            {clockTime(gap.start)} – {dayOf(gap.end)}
            {clockTime(gap.end)}
          </li>
        {/each}
      </ul>
    {/if}
    {#if log.incompleteTotal > 0}
      <p class="notice warning" role="status">
        {t('airlog.incomplete').replace('{count}', () => String(log.incompleteTotal))}
      </p>
      <ul>
        {#each log.incomplete as track, index (index)}
          <li>
            {track.artist || t('airlog.unknown_artist')} –
            {track.title || t('airlog.unknown_title')}
            <span class="muted">
              ({t('quota.plays').replace('{count}', () => String(track.plays))}) :
              {track.fields.map((field) => t(fieldKey(field))).join(', ')}
            </span>
          </li>
        {/each}
      </ul>
      <p><a href={resolve('/library')}>{t('airlog.fix')}</a></p>
    {/if}
  </section>

  <section class="card row">
    <label>
      {t('airlog.format')}
      <select bind:value={chosen}>
        {#each log.formats as item (item.id ?? '')}
          <option value={item.id ?? ''}>{item.name}</option>
        {/each}
      </select>
    </label>
    <a class="button" href={download} rel="external" download>{t('airlog.csv')}</a>
  </section>

  <section class="card scroll">
    <p>{t('airlog.total').replace('{count}', () => String(log.total))}</p>
    {#if log.total > log.lines.length}
      <p class="muted">
        {t('airlog.preview').replace('{count}', () => String(log.lines.length))}
      </p>
    {/if}
    {#if log.lines.some((line) => line.declared)}
      <p class="muted">{t('airlog.declared_help')}</p>
    {/if}
    {#if log.lines.length > 0}
      <table>
        <thead>
          <tr>
            {#each ['date', 'start_time', 'title', 'artist', 'composer', 'isrc', 'label', 'duration', 'mode'] as field (field)}
              <th>{t(fieldKey(field))}</th>
            {/each}
          </tr>
        </thead>
        <tbody>
          {#each log.lines as line, index (index)}
            <tr>
              <td>{dayOf(line.start)}</td>
              <td>{clockTime(line.start)}</td>
              <td>
                {line.title}
                {#if line.declared}<span class="badge">{t('airlog.declared')}</span>{/if}
              </td>
              <td>{line.artist}</td>
              <td>{line.composer}</td>
              <td>{line.isrc}</td>
              <td>{line.label}</td>
              <td>
                {line.duration ? shortDuration(line.duration) : t('airlog.duration_unknown')}
                {#if line.cut}<span class="badge wait">{t('airlog.field.cut')}</span>{/if}
              </td>
              <td>{t(line.live ? 'airlog.live' : 'airlog.h24')}</td>
            </tr>
          {/each}
        </tbody>
      </table>
    {/if}
  </section>

  {#key format.id}
    <AirLogFormatEditor {format} busy={actions.busy} onsave={save} ondelete={remove} />
  {/key}
</main>
