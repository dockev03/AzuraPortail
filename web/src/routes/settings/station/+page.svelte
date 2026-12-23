<script lang="ts">
  import { invalidateAll } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { untrack } from 'svelte';
  import { ApiError } from '#lib/api.ts';
  import { reloadTheme } from '#lib/appearance.ts';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import {
    previewTheme,
    removeImage,
    resetTheme,
    saveIdentity,
    saveTheme,
    uploadImage,
    type ImageKind,
    type Theme
  } from '#lib/station.ts';
  import ThemePreview from '#lib/ThemePreview.svelte';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();

  // Saisies en cours, indépendantes des données tant qu'elles ne sont pas enregistrées.
  let identity = $state(untrack(() => ({ ...data.station.identity })));
  let theme = $state<Theme>(untrack(() => ({ ...data.station.theme.settings })));
  let preview = $state.raw(untrack(() => data.station.theme));
  let error = $state('');
  let status = $state('');
  let busy = $state(false);

  const timeZones = Intl.supportedValuesOf('timeZone');
  const images = $derived([
    {
      kind: 'logo-light' as ImageKind,
      label: t('station.logo_light'),
      url: data.station.logoLight
    },
    { kind: 'logo-dark' as ImageKind, label: t('station.logo_dark'), url: data.station.logoDark },
    { kind: 'icon' as ImageKind, label: t('station.icon'), url: data.station.icon }
  ]);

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
        if (!stale) error = message(cause);
      }
    }, 150);
    return () => {
      stale = true;
      clearTimeout(timer);
    };
  });

  async function run(action: () => Promise<void>) {
    busy = true;
    error = '';
    status = '';
    try {
      await action();
      await invalidateAll();
      reloadTheme();
      status = t('station.saved');
    } catch (cause) {
      error = message(cause);
    } finally {
      busy = false;
    }
  }

  const reset = () =>
    run(async () => {
      await resetTheme();
      await invalidateAll();
      theme = { ...data.station.theme.settings };
    });

  function send(kind: ImageKind, input: HTMLInputElement) {
    const file = input.files?.[0];
    input.value = '';
    if (file) void run(() => uploadImage(kind, file));
  }
</script>

<svelte:head>
  <title>{pageTitle(data.branding.name, t('station.heading'))}</title>
</svelte:head>

<main>
  <p><a href={resolve('/')}>{t('nav.home')}</a></p>
  <h1>{t('station.heading')}</h1>

  {#if error}
    <p role="alert">{error}</p>
  {/if}
  <p role="status">{status}</p>

  <section class="card">
    <h2>{t('station.identity')}</h2>
    <form
      class="grid"
      onsubmit={(event) => {
        event.preventDefault();
        void run(() => saveIdentity($state.snapshot(identity)));
      }}
    >
      <label>
        {t('station.name')} <input required maxlength="200" bind:value={identity.name} />
      </label>
      <label>{t('station.slogan')} <input maxlength="300" bind:value={identity.slogan} /></label>
      <label>
        {t('station.time_zone')}
        <input required list="time-zones" bind:value={identity.timeZone} />
      </label>
      <datalist id="time-zones">
        {#each timeZones as zone (zone)}
          <option value={zone}></option>
        {/each}
      </datalist>
      <label>
        {t('station.language')}
        <select bind:value={identity.language}>
          <option value="fr">{t('station.language.fr')}</option>
        </select>
      </label>
      <p><button disabled={busy}>{t('station.save')}</button></p>
    </form>
  </section>

  <section class="card">
    <h2>{t('station.images')}</h2>
    <p class="muted">{t('station.images.hint')}</p>
    <div class="grid">
      {#each images as image (image.kind)}
        <div>
          <label>
            {image.label}
            <input
              type="file"
              accept="image/png,image/webp"
              disabled={busy}
              onchange={(event) => send(image.kind, event.currentTarget)}
            />
          </label>
          {#if image.url}
            <p><img class="sample" src={image.url} alt={image.label} /></p>
            {#if image.kind !== 'icon' || data.station.customIcon}
              <button
                type="button"
                disabled={busy}
                onclick={() => run(() => removeImage(image.kind))}
              >
                {t('station.remove')}
              </button>
            {/if}
          {/if}
          {#if image.kind === 'icon'}
            <p class="muted">{t('station.icon.hint')}</p>
          {/if}
        </div>
      {/each}
    </div>
  </section>

  <section class="card">
    <h2>{t('station.colors')}</h2>
    <form
      class="grid"
      onsubmit={(event) => {
        event.preventDefault();
        void run(() => saveTheme($state.snapshot(theme)));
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

    {#if preview.warnings.length > 0}
      <ul role="status">
        {#each preview.warnings as warning (warning)}
          <li>{t(`station.warning.${warning}`)}</li>
        {/each}
      </ul>
    {/if}

    <h3>{t('station.preview')}</h3>
    <div class="grid">
      <ThemePreview variables={preview.light} label={t('appearance.light')} />
      <ThemePreview variables={preview.dark} label={t('appearance.dark')} />
    </div>
  </section>
</main>

<style>
  .sample {
    max-height: 64px;
    max-width: 100%;
  }
</style>
