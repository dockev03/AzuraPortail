<script lang="ts">
  import { invalidateAll } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { ApiError, markAllRead, markRead, savePreferences } from '#lib/api.ts';
  import { stationTime } from '#lib/date.ts';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import { page } from '$app/state';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  let error = $state('');
  let status = $state('');

  async function run(action: () => Promise<void>, done = '') {
    error = '';
    status = '';
    try {
      await action();
      await invalidateAll();
      status = done;
    } catch (cause) {
      error = cause instanceof ApiError ? cause.message : errorMessage(undefined);
    }
  }
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('notifications.heading'))}</title>
</svelte:head>

<main>
  <p><a href={resolve('/')}>{t('nav.home')}</a></p>
  <h1>{t('notifications.heading')}</h1>

  <p>
    <label>
      <input
        type="checkbox"
        checked={data.settings.emailDigest}
        onchange={(event) => {
          const digest = event.currentTarget.checked;
          void run(() => savePreferences(digest), t('notifications.saved'));
        }}
      />
      {t('notifications.digest')}
    </label>
  </p>

  {#if error}
    <p role="alert">{error}</p>
  {/if}
  <p role="status">{status}</p>

  {#if data.list.unread > 0}
    <button type="button" onclick={() => run(markAllRead)}>{t('notifications.read_all')}</button>
  {/if}

  {#if data.list.items.length === 0}
    <p>{t('notifications.empty')}</p>
  {:else}
    <ul>
      {#each data.list.items as item (item.id)}
        <li>
          <h2>{item.title}</h2>
          <p>{stationTime(item.createdAt)}</p>
          <p>{item.text}</p>
          {#if !item.isRead}
            <strong>{t('notifications.unread')}</strong>
            <button type="button" onclick={() => run(() => markRead(item.id))}>
              {t('notifications.read')}
            </button>
          {/if}
        </li>
      {/each}
    </ul>
  {/if}
</main>
