<script lang="ts">
  import { invalidateAll } from '$app/navigation';
  import { untrack } from 'svelte';
  import { ApiError } from '#lib/api.ts';
  import { reloadTheme } from '#lib/appearance.ts';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import IdentityForm from '#lib/components/IdentityForm.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import ThemeCard from '#lib/components/ThemeCard.svelte';
  import {
    removeImage,
    saveAdSettings,
    saveArchiveSettings,
    saveIdentity,
    saveLoudness,
    saveSegmentSettings,
    uploadImage,
    type ImageKind
  } from '#lib/station.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();

  // Saisies en cours, indépendantes des données tant qu'elles ne sont pas enregistrées.
  let loudness = $state(untrack(() => ({ ...data.station.loudness })));
  let alertMinutes = $state(untrack(() => data.station.emptySlotAlertMinutes));
  let airedPercent = $state(untrack(() => data.station.adMinAiredPercent));
  let retentionDays = $state(untrack(() => data.station.archiveRetentionDays));
  let error = $state('');
  let status = $state('');
  let busy = $state(false);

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
  <PageHeader title={t('station.heading')} />

  {#if error}
    <Notice kind="error">{error}</Notice>
  {/if}
  {#if status}
    <Notice kind="success">{status}</Notice>
  {/if}

  <section class="card">
    <h2>{t('station.identity')}</h2>
    <IdentityForm
      initial={data.station.identity}
      {busy}
      onsave={(identity) => run(() => saveIdentity(identity))}
    />
  </section>

  <section class="card">
    <h2>{t('station.loudness')}</h2>
    <p class="muted">{t('station.loudness.hint')}</p>
    <form
      class="grid"
      onsubmit={(event) => {
        event.preventDefault();
        void run(() => saveLoudness($state.snapshot(loudness)));
      }}
    >
      <label>
        {t('station.loudness.lufs')}
        <input type="number" required min="-30" max="-10" step="0.5" bind:value={loudness.lufs} />
      </label>
      <label>
        {t('station.loudness.peak')}
        <input type="number" required min="-6" max="0" step="0.1" bind:value={loudness.peakDb} />
      </label>
      <p><button disabled={busy}>{t('station.save')}</button></p>
    </form>
  </section>

  <section class="card">
    <h2>{t('station.slots')}</h2>
    <p class="muted">{t('station.slots.hint')}</p>
    <form
      class="grid"
      onsubmit={(event) => {
        event.preventDefault();
        void run(() => saveSegmentSettings(alertMinutes));
      }}
    >
      <label>
        {t('station.slots.alert')}
        <input type="number" required min="5" max="1440" bind:value={alertMinutes} />
      </label>
      <p><button disabled={busy}>{t('station.save')}</button></p>
    </form>
  </section>

  <section class="card">
    <h2>{t('station.ads')}</h2>
    <p class="muted">{t('station.ads.hint')}</p>
    <form
      class="grid"
      onsubmit={(event) => {
        event.preventDefault();
        void run(() => saveAdSettings(airedPercent));
      }}
    >
      <label>
        {t('station.ads.percent')}
        <input type="number" required min="50" max="100" bind:value={airedPercent} />
      </label>
      <p><button disabled={busy}>{t('station.save')}</button></p>
    </form>
  </section>

  <section class="card">
    <h2>{t('station.archive')}</h2>
    <p class="muted">{t('station.archive.hint')}</p>
    <form
      class="grid"
      onsubmit={(event) => {
        event.preventDefault();
        void run(() => saveArchiveSettings(retentionDays));
      }}
    >
      <label>
        {t('station.archive.days')}
        <input type="number" required min="31" max="365" bind:value={retentionDays} />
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

  <ThemeCard view={data.station.theme} {busy} {run} onerror={(value) => (error = value)} />
</main>

<style>
  .sample {
    max-height: 64px;
    max-width: 100%;
  }
</style>
