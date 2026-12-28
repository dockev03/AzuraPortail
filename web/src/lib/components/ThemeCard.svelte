<script lang="ts">
  import FilePicker from '#lib/components/FilePicker.svelte';
  import { invalidateAll } from '$app/navigation';
  import Download from '@lucide/svelte/icons/download';
  import { untrack } from 'svelte';
  import { ApiError } from '#lib/api.ts';
  import Notice from '#lib/components/Notice.svelte';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import {
    importTheme,
    previewTheme,
    resetTheme,
    saveTheme,
    type Theme,
    type ThemeView
  } from '#lib/station.ts';
  import ThemePreview from '#lib/ThemePreview.svelte';

  interface Props {
    view: ThemeView;
    busy: boolean;
    /** Exécute une écriture : erreurs, message de réussite et relecture sont à la page. */
    run: (action: () => Promise<void>) => Promise<void>;
    onerror: (message: string) => void;
    /** Après l'enregistrement, dans la même action. */
    onsaved?: () => Promise<void>;
  }

  let { view, busy, run, onerror, onsaved }: Props = $props();

  let theme = $state<Theme>(untrack(() => ({ ...view.settings })));
  let preview = $state.raw(untrack(() => view));
  let imported = $state.raw<{ ignoredColors: boolean }>();

  const message = (cause: unknown) =>
    cause instanceof ApiError ? cause.message : errorMessage(undefined);

  // Aperçu en direct : le serveur calcule les nuances. Seule la dernière réponse compte.
  $effect(() => {
    const draft = $state.snapshot(theme);
    let stale = false;
    const timer = setTimeout(async () => {
      try {
        const next = await previewTheme(draft);
        if (!stale) preview = next;
      } catch (cause) {
        if (!stale) onerror(message(cause));
      }
    }, 150);
    return () => {
      stale = true;
      clearTimeout(timer);
    };
  });

  async function read(input: HTMLInputElement) {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    onerror('');
    imported = undefined;
    try {
      const result = await importTheme(file);
      theme = { ...result.theme.settings };
      imported = result;
    } catch (cause) {
      onerror(message(cause));
    }
  }

  function act(action: () => Promise<void>) {
    imported = undefined;
    void run(action);
  }

  const save = () =>
    act(async () => {
      await saveTheme($state.snapshot(theme));
      await onsaved?.();
    });

  const reset = () =>
    act(async () => {
      await resetTheme();
      await invalidateAll();
      theme = { ...view.settings };
    });
</script>

<section class="card">
  <h2>{t('station.colors')}</h2>
  <form
    class="grid"
    onsubmit={(event) => {
      event.preventDefault();
      save();
    }}
  >
    <label>{t('station.primary')} <input type="color" bind:value={theme.primary} /></label>
    <label>{t('station.secondary')} <input type="color" bind:value={theme.secondary} /></label>
    <label>
      {t('station.appearance')}
      <select bind:value={theme.appearance}>
        <option value="auto">{t('appearance.auto')}</option>
        <option value="light">{t('appearance.light')}</option>
        <option value="dark">{t('appearance.dark')}</option>
      </select>
    </label>
    <label>
      {t('station.radius')}
      <select bind:value={theme.radius}>
        <option value="small">{t('station.radius.small')}</option>
        <option value="medium">{t('station.radius.medium')}</option>
        <option value="large">{t('station.radius.large')}</option>
      </select>
    </label>
    <label>
      {t('station.density')}
      <select bind:value={theme.density}>
        <option value="compact">{t('station.density.compact')}</option>
        <option value="comfortable">{t('station.density.comfortable')}</option>
        <option value="spacious">{t('station.density.spacious')}</option>
      </select>
    </label>
    <p>
      <button disabled={busy}>{t('station.save')}</button>
      <button type="button" disabled={busy} onclick={reset}>{t('station.reset')}</button>
    </p>
  </form>

  <h3>{t('station.theme_file')}</h3>
  <p class="muted">{t('station.theme_file_hint')}</p>
  <div class="row">
    <FilePicker
      compact
      label={t('station.theme_import')}
      accept="application/json,.json"
      disabled={busy}
      onchange={(input) => read(input)}
    />
    <a class="button ghost" href="/api/settings/theme/export" rel="external" download>
      <Download size={18} strokeWidth={1.5} aria-hidden="true" />
      {t('station.theme_export')}
    </a>
  </div>
  {#if imported}
    <Notice kind="success">{t('station.theme_read')}</Notice>
    {#if imported.ignoredColors}
      <Notice kind="warning">{t('station.theme_ignored')}</Notice>
    {/if}
  {/if}

  {#if preview.warnings.length > 0}
    <Notice kind="warning">
      {#each preview.warnings as warning (warning)}
        <p>{t(`station.warning.${warning}`)}</p>
      {/each}
    </Notice>
  {/if}

  <h3>{t('station.preview')}</h3>
  <div class="grid">
    <ThemePreview variables={preview.light} label={t('appearance.light')} />
    <ThemePreview variables={preview.dark} label={t('appearance.dark')} />
  </div>
</section>
