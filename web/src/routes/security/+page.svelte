<script lang="ts">
  import { invalidateAll } from '$app/navigation';
  import { resolve } from '$app/paths';
  import {
    ApiError,
    confirmOtp,
    disableOtp,
    renewRecoveryCodes,
    revokeTrustedDevice,
    sendCode,
    setupOtp,
    type OtpSetup
  } from '#lib/api.ts';
  import CodeForm from '#lib/CodeForm.svelte';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import { qrPath } from '#lib/qr.ts';
  import { page } from '$app/state';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  let error = $state('');
  let setup = $state<OtpSetup>();
  let recoveryCodes = $state<string[]>([]);
  /** Action sensible en attente d'un code récent. */
  let waiting = $state<() => Promise<void>>();

  const qr = $derived(setup && qrPath(setup.uri));

  async function run(action: () => Promise<void>) {
    error = '';
    try {
      await action();
    } catch (cause) {
      if (cause instanceof ApiError && cause.code === 'otp_code_required') waiting = action;
      else error = cause instanceof ApiError ? cause.message : errorMessage(undefined);
    }
  }

  async function resume(code: string) {
    await sendCode(code);
    const action = waiting;
    waiting = undefined;
    if (action) await run(action);
  }

  const start = async () => {
    setup = await setupOtp();
  };

  const renew = async () => {
    recoveryCodes = (await renewRecoveryCodes()).recoveryCodes;
    await invalidateAll();
  };

  const disable = async () => {
    await disableOtp();
    await invalidateAll();
  };

  const revoke = (id: string) => async () => {
    await revokeTrustedDevice(id);
    await invalidateAll();
  };

  async function confirm(code: string) {
    recoveryCodes = (await confirmOtp(code)).recoveryCodes;
    setup = undefined;
    await invalidateAll();
  }
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('security.heading'))}</title>
</svelte:head>

<main>
  <p><a href={resolve('/')}>{t('nav.home')}</a></p>
  <h1>{t('security.heading')}</h1>
  <h2>{t('otp.heading')}</h2>

  {#if error}
    <p role="alert">{error}</p>
  {/if}

  {#if recoveryCodes.length > 0}
    <h3>{t('security.codes_heading')}</h3>
    <p role="status">{t('security.codes_hint')}</p>
    <ul>
      {#each recoveryCodes as code (code)}
        <li><code>{code}</code></li>
      {/each}
    </ul>
    <button type="button" onclick={() => (recoveryCodes = [])}>{t('security.codes_done')}</button>
  {:else if waiting}
    <CodeForm
      label={t('otp.prompt_sensitive')}
      onsubmit={resume}
      oncancel={() => (waiting = undefined)}
    />
  {:else if setup && qr}
    <p>{t('security.scan')}</p>
    <svg
      role="img"
      aria-label={t('security.qr')}
      viewBox="0 0 {qr.size} {qr.size}"
      width="240"
      height="240"
      shape-rendering="crispEdges"
    >
      <!-- Toujours sombre sur blanc, même en thème sombre : sinon illisible pour les téléphones. -->
      <rect width="100%" height="100%" fill="#fff" />
      <path d={qr.path} fill="#000" />
    </svg>
    <p>{t('security.secret')} <code>{setup.secret}</code></p>
    <CodeForm
      label={t('security.first_code')}
      onsubmit={confirm}
      oncancel={() => (setup = undefined)}
    />
  {:else if data.otp.isActive}
    <p>{t('security.on')}</p>
    <p>
      {t('security.codes_left').replace('{count}', () => String(data.otp.recoveryCodesLeft))}
    </p>
    <button type="button" onclick={() => run(renew)}>{t('security.codes_renew')}</button>
    <button type="button" onclick={() => run(start)}>{t('security.replace')}</button>
    {#if data.otp.isMandatory}
      <p>{t('security.mandatory')}</p>
    {:else}
      <button type="button" onclick={() => run(disable)}>{t('security.disable')}</button>
    {/if}

    <h2>{t('security.devices')}</h2>
    {#if data.otp.trustedDevices.length === 0}
      <p>{t('security.devices_none')}</p>
    {:else}
      <ul>
        {#each data.otp.trustedDevices as device (device.id)}
          <li>
            {device.name}
            <button type="button" onclick={() => run(revoke(device.id))}>
              {t('security.devices_revoke')}
            </button>
          </li>
        {/each}
      </ul>
    {/if}
  {:else}
    <p>{t('security.off')}</p>
    <button type="button" onclick={() => run(start)}>{t('security.activate')}</button>
  {/if}
</main>
