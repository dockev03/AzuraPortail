<script lang="ts">
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import { t } from '#lib/i18n/index.ts';
  import {
    emptyFormat,
    fieldKey,
    fieldsFor,
    move,
    regroup,
    type AirLogField,
    type AirLogFormat,
    type Grouping
  } from '#lib/statistics.ts';
  import { untrack } from 'svelte';

  interface Props {
    /** Format choisi : modifiable, ou modèle d'un nouveau s'il est intégré. */
    format: AirLogFormat;
    busy: boolean;
    onsave: (format: AirLogFormat) => void;
    ondelete: (id: string) => void;
  }

  let { format, busy, onsave, ondelete }: Props = $props();

  const copy = () => {
    const value = $state.snapshot(format) as AirLogFormat;
    return value.id ? value : { ...value, name: '' };
  };
  let form = $state(untrack(copy));
  let added = $state<AirLogField>('title');

  const add = () => {
    form.layout.columns.push({
      field: added,
      header: added === 'text' ? '' : t(fieldKey(added)),
      value: added === 'text' ? '' : null
    });
  };
</script>

<section class="card">
  <h2>{t(form.id ? 'airlog.format_edit' : 'airlog.format_new')}</h2>
  <p class="muted">{t('airlog.format_help')}</p>
  <form
    onsubmit={(event) => {
      event.preventDefault();
      onsave($state.snapshot(form) as AirLogFormat);
    }}
  >
    <div class="row">
      <label>
        {t('airlog.format_name')} <input required maxlength="80" bind:value={form.name} />
      </label>
      <label>
        {t('airlog.grouping')}
        <select
          value={form.layout.grouping}
          onchange={(event) =>
            (form.layout = regroup(form.layout, event.currentTarget.value as Grouping))}
        >
          <option value="play">{t('airlog.grouping_play')}</option>
          <option value="title">{t('airlog.grouping_title')}</option>
        </select>
      </label>
      <label>
        {t('airlog.separator')}
        <select bind:value={form.layout.separator}>
          <option value="semicolon">{t('airlog.separator_semicolon')}</option>
          <option value="comma">{t('airlog.separator_comma')}</option>
          <option value="tab">{t('airlog.separator_tab')}</option>
        </select>
      </label>
      <label>
        {t('airlog.date_format')}
        <select bind:value={form.layout.dateFormat}>
          <option value="dmy">31/12/2026</option>
          <option value="iso">2026-12-31</option>
        </select>
      </label>
      <label>
        {t('airlog.duration_format')}
        <select bind:value={form.layout.durationFormat}>
          <option value="clock">00:03:25</option>
          <option value="seconds">205</option>
        </select>
      </label>
      <label>
        <input type="checkbox" bind:checked={form.layout.hasHeader} />
        {t('airlog.has_header')}
      </label>
    </div>

    <ol>
      {#each form.layout.columns as column, index (index)}
        <li class="row">
          <span class="muted">{t(fieldKey(column.field))}</span>
          <label>
            {t('airlog.column_header')}
            <input required maxlength="100" bind:value={column.header} />
          </label>
          {#if column.field === 'text'}
            <label>
              {t('airlog.column_value')}
              <input required maxlength="100" bind:value={column.value} />
            </label>
          {/if}
          <button
            type="button"
            class="ghost"
            disabled={index === 0}
            onclick={() => (form.layout.columns = move(form.layout.columns, index, -1))}
          >
            {t('airlog.up')}
          </button>
          <button
            type="button"
            class="ghost"
            disabled={index === form.layout.columns.length - 1}
            onclick={() => (form.layout.columns = move(form.layout.columns, index, 1))}
          >
            {t('airlog.down')}
          </button>
          <button type="button" class="ghost" onclick={() => form.layout.columns.splice(index, 1)}>
            {t('airlog.remove_column')}
          </button>
        </li>
      {/each}
    </ol>

    <div class="row">
      <label>
        {t('airlog.add_field')}
        <select bind:value={added}>
          {#each fieldsFor(form.layout.grouping) as field (field)}
            <option value={field}>{t(fieldKey(field))}</option>
          {/each}
        </select>
      </label>
      <button
        type="button"
        class="ghost"
        disabled={form.layout.columns.length >= 40 ||
          !fieldsFor(form.layout.grouping).includes(added)}
        onclick={add}
      >
        {t('airlog.add_column')}
      </button>
    </div>

    <div class="row">
      <button disabled={busy || form.layout.columns.length === 0}>{t('common.save')}</button>
      <button type="button" class="ghost" onclick={() => (form = emptyFormat())}>
        {t('airlog.format_new')}
      </button>
      {#if form.id}
        <ConfirmButton
          label={t('airlog.format_delete')}
          warning={t('airlog.format_delete_confirm')}
          disabled={busy}
          onconfirm={() => ondelete(form.id!)}
        />
      {/if}
    </div>
  </form>
</section>
