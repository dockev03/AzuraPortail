<script lang="ts">
  import { invalidateAll } from '$app/navigation';
  import {
    confirmOtp,
    disableOtp,
    renewRecoveryCodes,
    revokeTrustedDevice,
    setupOtp,
    type OtpSetup
  } from '#lib/api.ts';
  import CodeForm from '#lib/CodeForm.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { qrPath } from '#lib/qr.ts';
  import { page } from '$app/state';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();
  let setup = $state<OtpSetup>();
  let recoveryCodes = $state<string[]>([]);

  const qr = $derived(setup && qrPath(setup.uri));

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
  <PageHeader title={t('security.heading')} />

  <Messages {actions} />

  <section class="card">
    <h2>{t('otp.heading')}</h2>

    {#if recoveryCodes.length > 0}
      <h3>{t('security.codes_heading')}</h3>
      <p role="status">{t('security.codes_hint')}</p>
      <ul>
        {#each recoveryCodes as code (code)}
          <li><code>{code}</code></li>
        {/each}
      </ul>
      <button type="button" onclick={() => (recoveryCodes = [])}>{t('security.codes_done')}</button>
    {:else if actions.waiting}
      <CodeForm
        label={t('otp.prompt_sensitive')}
        onsubmit={actions.resume}
        oncancel={actions.cancel}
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
      <button type="button" onclick={() => actions.run(renew)}>{t('security.codes_renew')}</button>
      <button type="button" onclick={() => actions.run(start)}>{t('security.replace')}</button>
      {#if data.otp.isMandatory}
        <p>{t('security.mandatory')}</p>
      {:else}
        <button type="button" onclick={() => actions.run(disable)}>{t('security.disable')}</button>
      {/if}

      <h2>{t('security.devices')}</h2>
      {#if data.otp.trustedDevices.length === 0}
        <p>{t('security.devices_none')}</p>
      {:else}
        <ul>
          {#each data.otp.trustedDevices as device (device.id)}
            <li>
              {device.name}
              <button type="button" onclick={() => actions.run(revoke(device.id))}>
                {t('security.devices_revoke')}
              </button>
            </li>
          {/each}
        </ul>
      {/if}
    {:else}
      <p>{t('security.off')}</p>
      <button type="button" onclick={() => actions.run(start)}>{t('security.activate')}</button>
    {/if}
  </section>
</main>
