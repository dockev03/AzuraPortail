<script lang="ts">
  import { invalidateAll } from '$app/navigation';
  import { page } from '$app/state';
  import { createApiKey, revokeApiKey } from '#lib/api.ts';
  import CodeForm from '#lib/CodeForm.svelte';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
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
  let shown = $state('');

  const create = async () => {
    shown = (await createApiKey(name)).key;
    name = '';
    await invalidateAll();
  };

  const revoke = (id: string) => async () => {
    await revokeApiKey(id);
    await invalidateAll();
  };
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('api_keys.heading'))}</title>
</svelte:head>

<main>
  <PageHeader title={t('api_keys.heading')} subtitle={t('api_keys.hint')} />

  <Messages {actions} />

  {#if actions.waiting}
    <div class="card">
      <CodeForm
        label={t('otp.prompt_sensitive')}
        onsubmit={actions.resume}
        oncancel={actions.cancel}
      />
    </div>
  {:else if shown}
    <div class="card">
      <p role="status">{t('api_keys.key')}</p>
      <code>{shown}</code>
      <button type="button" onclick={() => (shown = '')}>{t('api_keys.done')}</button>
    </div>
  {:else}
    <form
      class="card row"
      onsubmit={(event) => {
        event.preventDefault();
        void actions.run(create);
      }}
    >
      <label>{t('api_keys.name')} <input bind:value={name} maxlength="100" required /></label>
      <button type="submit" disabled={actions.busy}>{t('api_keys.add')}</button>
    </form>
  {/if}

  {#if data.keys.length === 0}
    <Empty text={t('api_keys.empty')} />
  {:else}
    <ul class="list-plain">
      {#each data.keys as key (key.id)}
        <li class="card row">
          <strong>{key.name}</strong>
          <span class={['badge', { ok: !key.isRevoked }]}>
            {t(key.isRevoked ? 'api_keys.revoked' : 'api_keys.active')}
          </span>
          {#if key.lastUsedAt}
            <span class="muted">
              {t('api_keys.last_used').replace('{date}', () => stationTime(key.lastUsedAt!))}
            </span>
          {/if}
          {#if !key.isRevoked}
            <ConfirmButton
              label={t('api_keys.revoke')}
              warning={t('api_keys.revoke_confirm')}
              disabled={actions.busy}
              onconfirm={() => void actions.run(revoke(key.id))}
            />
          {/if}
        </li>
      {/each}
    </ul>
  {/if}
</main>
