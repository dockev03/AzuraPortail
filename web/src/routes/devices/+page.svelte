<script lang="ts">
  import { invalidateAll } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { page } from '$app/state';
  import { ApiError, createDevice, revokeDevice, sendCode, type DeviceKind } from '#lib/api.ts';
  import CodeForm from '#lib/CodeForm.svelte';
  import { stationTime } from '#lib/date.ts';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  let error = $state('');
  let name = $state('');
  let kind = $state<DeviceKind>('antenna_live');
  let pairingCode = $state('');
  /** Action sensible en attente d'un code récent. */
  let waiting = $state<() => Promise<void>>();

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

  const create = async () => {
    pairingCode = (await createDevice(name, kind)).code;
    name = '';
    await invalidateAll();
  };

  const revoke = (id: string) => async () => {
    await revokeDevice(id);
    await invalidateAll();
  };

  const submit = () => run(create);
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('devices.heading'))}</title>
</svelte:head>

<main>
  <p><a href={resolve('/')}>{t('nav.home')}</a></p>
  <h1>{t('devices.heading')}</h1>

  {#if error}
    <p role="alert">{error}</p>
  {/if}

  {#if waiting}
    <CodeForm
      label={t('otp.prompt_sensitive')}
      onsubmit={resume}
      oncancel={() => (waiting = undefined)}
    />
  {:else if pairingCode}
    <p role="status">{t('devices.code')}</p>
    <p><code>{pairingCode}</code></p>
    <button type="button" onclick={() => (pairingCode = '')}>{t('devices.done')}</button>
  {:else}
    <form
      onsubmit={(event) => {
        event.preventDefault();
        submit();
      }}
    >
      <label>{t('devices.name')} <input bind:value={name} maxlength="100" required /></label>
      <label>
        {t('devices.kind')}
        <select bind:value={kind}>
          <option value="antenna_live">{t('devices.kind_antenna_live')}</option>
          <option value="encoder">{t('devices.kind_encoder')}</option>
        </select>
      </label>
      <button type="submit">{t('devices.add')}</button>
    </form>
  {/if}

  {#if data.devices.length === 0}
    <p>{t('devices.empty')}</p>
  {:else}
    <ul>
      {#each data.devices as device (device.id)}
        <li>
          {device.name} · {t(`devices.kind_${device.kind}`)} · {t(
            `devices.status_${device.status}`
          )}
          {#if device.lastSeenAt}
            · {t('devices.last_seen').replace('{date}', () => stationTime(device.lastSeenAt!))}
          {/if}
          {#if device.status !== 'revoked'}
            <button type="button" onclick={() => run(revoke(device.id))}>
              {t('devices.revoke')}
            </button>
          {/if}
        </li>
      {/each}
    </ul>
  {/if}
</main>
