<script lang="ts">
  import { invalidateAll } from '$app/navigation';
  import { resolve } from '$app/paths';
  import Check from '@lucide/svelte/icons/check';
  import Circle from '@lucide/svelte/icons/circle';
  import { untrack } from 'svelte';
  import { ApiError } from '#lib/api.ts';
  import { reloadTheme } from '#lib/appearance.ts';
  import IdentityForm from '#lib/components/IdentityForm.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import ThemeCard from '#lib/components/ThemeCard.svelte';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import {
    confirmStep,
    dismissSetup,
    neighbour,
    resumeAt,
    setupSteps,
    testAzuraCast,
    testMail,
    type AzuraCastTest,
    type MailTest,
    type SetupStep
  } from '#lib/setup.ts';
  import { saveIdentity } from '#lib/station.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();

  let current = $state<SetupStep>(untrack(() => resumeAt(data.setup.done)));
  let azuracast = $state.raw<AzuraCastTest>();
  let mail = $state.raw<MailTest>();
  let error = $state('');
  let status = $state('');
  let busy = $state(false);

  const done = $derived(data.setup.done);
  const previous = $derived(neighbour(current, -1));
  const next = $derived(neighbour(current, 1));

  // Noms des variables d'environnement : identiques dans toutes les langues.
  const azuracastVariables = 'AzuraCast__BaseUrl, AzuraCast__StationId, AzuraCast__ApiKey';
  const mailVariables =
    'Smtp__Host, Smtp__Port, Smtp__Security, Smtp__User, Smtp__Password, Smtp__From';

  const yesNo = (value: boolean) => t(value ? 'setup.yes' : 'setup.no');

  function open(step: SetupStep) {
    current = step;
    error = '';
    status = '';
  }

  async function run(action: () => Promise<void>, success = t('station.saved')) {
    busy = true;
    error = '';
    status = '';
    try {
      await action();
      await invalidateAll();
      reloadTheme();
      status = success;
    } catch (cause) {
      error = cause instanceof ApiError ? cause.message : errorMessage(undefined);
    } finally {
      busy = false;
    }
  }

  // Le résultat est montré à part : pas de message de réussite générique.
  const runAzuraCast = () => {
    azuracast = undefined;
    void run(async () => {
      azuracast = await testAzuraCast();
    }, '');
  };

  const runMail = () => {
    mail = undefined;
    void run(async () => {
      mail = await testMail();
    }, '');
  };
</script>

<svelte:head>
  <title>{pageTitle(data.branding.name, t('setup.heading'))}</title>
</svelte:head>

<main>
  <PageHeader title={t('setup.heading')} subtitle={t('setup.subtitle')} />

  <nav class="steps" aria-label={t('setup.steps')}>
    {#each setupSteps as step, rank (step)}
      <button
        type="button"
        class="ghost"
        aria-current={step === current ? 'step' : undefined}
        onclick={() => open(step)}
      >
        {#if done.includes(step)}
          <Check size={18} strokeWidth={2} aria-hidden="true" />
        {:else}
          <Circle size={18} strokeWidth={1.5} aria-hidden="true" />
        {/if}
        <span>{rank + 1}. {t(`setup.step.${step}`)}</span>
        <span class="muted">{t(done.includes(step) ? 'setup.done' : 'setup.todo')}</span>
      </button>
    {/each}
  </nav>

  {#if data.setup.completed}
    <Notice kind="success">{t('setup.completed')}</Notice>
  {/if}
  {#if error}
    <Notice kind="error">{error}</Notice>
  {/if}
  {#if status}
    <Notice kind="success">{status}</Notice>
  {/if}

  {#if current === 'admin'}
    <section class="card">
      <h2>{t('setup.step.admin')}</h2>
      <p>{t('setup.admin.intro')}</p>
      {#if data.setup.admins < 2}
        <Notice kind="warning">{t('setup.admin.alone')}</Notice>
      {:else}
        <p>{t('setup.admin.count').replace('{count}', () => String(data.setup.admins))}</p>
      {/if}
      <div class="row">
        <button type="button" disabled={busy} onclick={() => run(() => confirmStep('admin'))}>
          {t('setup.confirm')}
        </button>
        <a class="button ghost" href={resolve('/accounts')}>{t('setup.admin.invite')}</a>
      </div>
    </section>
  {:else if current === 'station'}
    <section class="card">
      <h2>{t('setup.step.station')}</h2>
      <p class="muted">{t('setup.station.intro')}</p>
      <IdentityForm
        initial={data.station.identity}
        {busy}
        onsave={(identity) =>
          run(async () => {
            await saveIdentity(identity);
            await confirmStep('station');
          })}
      />
    </section>
  {:else if current === 'theme'}
    <p class="muted">
      {t('setup.theme.intro')}
      <a href={resolve('/settings/station')}>{t('setup.theme.logo')}</a>
    </p>
    <ThemeCard
      view={data.station.theme}
      {busy}
      {run}
      onerror={(value) => (error = value)}
      onsaved={() => confirmStep('theme')}
    />
  {:else if current === 'azuracast'}
    <section class="card">
      <h2>{t('setup.step.azuracast')}</h2>
      <p class="muted">{t('setup.azuracast.intro')}</p>
      <dl>
        <dt>{t('setup.azuracast.address')}</dt>
        <dd>{data.setup.azuracast.address ?? t('setup.missing')}</dd>
        <dt>{t('setup.azuracast.station')}</dt>
        <dd>{data.setup.azuracast.stationId || t('setup.missing')}</dd>
        <dt>{t('setup.azuracast.key')}</dt>
        <dd>{yesNo(data.setup.azuracast.hasKey)}</dd>
      </dl>
      <p class="muted">{t('setup.variables')} <code>{azuracastVariables}</code></p>
      <button type="button" disabled={busy} onclick={runAzuraCast}>{t('setup.test')}</button>
      {#if azuracast}
        {#each azuracast.checks as check (check.name)}
          <Notice kind={check.code ? 'error' : 'success'}>
            <strong>{t(`setup.check.${check.name}`)}</strong> :
            {t(check.code ? `setup.failure.${check.code}` : 'setup.ok')}
          </Notice>
        {/each}
        <p class="muted">{t('setup.azuracast.limit')}</p>
      {/if}
    </section>
  {:else}
    <section class="card">
      <h2>{t('setup.step.mail')}</h2>
      <p class="muted">{t('setup.mail.intro')}</p>
      <dl>
        <dt>{t('setup.mail.host')}</dt>
        <dd>
          {data.setup.mail.host
            ? `${data.setup.mail.host}:${data.setup.mail.port}`
            : t('setup.missing')}
        </dd>
        <dt>{t('setup.mail.security')}</dt>
        <dd>{t(`setup.mail.security.${data.setup.mail.security}`)}</dd>
        <dt>{t('setup.mail.from')}</dt>
        <dd>{data.setup.mail.from ?? t('setup.missing')}</dd>
        <dt>{t('setup.mail.user')}</dt>
        <dd>{yesNo(data.setup.mail.hasUser)}</dd>
        <dt>{t('setup.mail.password')}</dt>
        <dd>{yesNo(data.setup.mail.hasPassword)}</dd>
      </dl>
      <p class="muted">{t('setup.variables')} <code>{mailVariables}</code></p>
      <Notice kind={data.worker ? 'success' : 'warning'}>
        {t(data.worker ? 'setup.mail.worker_ok' : 'setup.mail.worker_down')}
      </Notice>
      <button type="button" disabled={busy} onclick={runMail}>{t('setup.mail.test')}</button>
      {#if mail}
        <Notice kind={mail.code ? 'error' : 'success'}>
          {mail.code
            ? t(`setup.failure.${mail.code}`)
            : t('setup.mail.sent').replace('{to}', () => mail?.to ?? '')}
        </Notice>
      {/if}
    </section>
  {/if}

  <div class="row actions">
    {#if previous}
      <button type="button" class="ghost" onclick={() => open(previous)}>
        {t('setup.previous')}
      </button>
    {/if}
    {#if next}
      <button type="button" class="ghost" onclick={() => open(next)}>
        {t(done.includes(current) ? 'setup.next' : 'setup.later')}
      </button>
    {/if}
    {#if !data.setup.completed}
      <button
        type="button"
        class="ghost"
        disabled={busy}
        onclick={() => run(() => dismissSetup(!data.setup.dismissed))}
      >
        {t(data.setup.dismissed ? 'setup.remind' : 'setup.dismiss')}
      </button>
    {/if}
  </div>
</main>

<style>
  .steps {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(min(11rem, 100%), 1fr));
    gap: 0.5rem;
    margin-block: var(--space);
  }

  .steps button {
    border-radius: var(--radius-block);
    display: grid;
    grid-template-columns: auto 1fr;
    align-items: center;
    gap: 0.25rem 0.5rem;
    text-align: start;
  }

  .steps button .muted {
    grid-column: 2;
    font-weight: 400;
  }

  .steps button[aria-current='step'] {
    background: var(--surface-1);
    outline: 2px solid var(--primary);
  }

  dl {
    display: grid;
    grid-template-columns: auto 1fr;
    gap: 0.25rem 1rem;
  }

  dd {
    margin: 0;
    overflow-wrap: anywhere;
  }

  code {
    overflow-wrap: anywhere;
  }

  .actions {
    margin-block: var(--space);
  }
</style>
