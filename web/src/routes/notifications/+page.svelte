<script lang="ts">
  import { invalidateAll } from '$app/navigation';
  import { ApiError, markAllRead, markRead, savePreferences } from '#lib/api.ts';
  import Empty from '#lib/components/Empty.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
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
  <PageHeader title={t('notifications.heading')}>
    {#if data.list.unread > 0}
      <button type="button" onclick={() => run(markAllRead)}>{t('notifications.read_all')}</button>
    {/if}
  </PageHeader>

  <p>
    <label class="check">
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
    <Notice kind="error">{error}</Notice>
  {/if}
  {#if status}
    <Notice kind="success">{status}</Notice>
  {/if}

  {#if data.list.items.length === 0}
    <Empty text={t('notifications.empty')} />
  {:else}
    <ul class="list-plain">
      {#each data.list.items as item (item.id)}
        <li class="card">
          <h2>{item.title}</h2>
          <p class="muted">{stationTime(item.createdAt)}</p>
          <p>{item.text}</p>
          {#if !item.isRead}
            <div class="row">
              <span class="badge">● {t('notifications.unread')}</span>
              <button type="button" class="ghost" onclick={() => run(() => markRead(item.id))}>
                {t('notifications.read')}
              </button>
            </div>
          {/if}
        </li>
      {/each}
    </ul>
  {/if}
</main>
