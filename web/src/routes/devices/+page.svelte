<script lang="ts">
  import { invalidateAll } from '$app/navigation';
  import { page } from '$app/state';
  import { createDevice, revokeDevice, type DeviceKind } from '#lib/api.ts';
  import CodeForm from '#lib/CodeForm.svelte';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import { stationTime } from '#lib/date.ts';
  import { t } from '#lib/i18n/index.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();
  let name = $state('');
  let kind = $state<DeviceKind>('antenna_live');
  let pairingCode = $state('');

  const create = async () => {
    pairingCode = (await createDevice(name, kind)).code;
    name = '';
    await invalidateAll();
  };

  const revoke = (id: string) => async () => {
    await revokeDevice(id);
    await invalidateAll();
  };

  const submit = () => actions.run(create);
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('devices.heading'))}</title>
</svelte:head>

<main>
  <PageHeader title={t('devices.heading')} />

  <Messages {actions} />

  {#if actions.waiting}
    <div class="card">
      <CodeForm
        label={t('otp.prompt_sensitive')}
        onsubmit={actions.resume}
        oncancel={actions.cancel}
      />
    </div>
  {:else if pairingCode}
    <div class="card">
      <p role="status">{t('devices.code')}</p>
      <code class="figure">{pairingCode}</code>
      <button type="button" onclick={() => (pairingCode = '')}>{t('devices.done')}</button>
    </div>
  {:else}
    <form
      class="card row"
      onsubmit={(event) => {
        event.preventDefault();
        void submit();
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
      <button type="submit" disabled={actions.busy}>{t('devices.add')}</button>
    </form>
  {/if}

  {#if data.devices.length === 0}
    <Empty text={t('devices.empty')} />
  {:else}
    <ul class="list-plain">
      {#each data.devices as device (device.id)}
        <li class="card row">
          <strong>{device.name}</strong>
          <span class="muted">{t(`devices.kind_${device.kind}`)}</span>
          <span
            class={['badge', { ok: device.status === 'paired', wait: device.status === 'pending' }]}
          >
            {t(`devices.status_${device.status}`)}
          </span>
          {#if device.lastSeenAt}
            <span class="muted">
              {t('devices.last_seen').replace('{date}', () => stationTime(device.lastSeenAt!))}
            </span>
          {/if}
          {#if device.status !== 'revoked'}
            <button type="button" class="ghost" onclick={() => actions.run(revoke(device.id))}>
              {t('devices.revoke')}
            </button>
          {/if}
        </li>
      {/each}
    </ul>
  {/if}
</main>
