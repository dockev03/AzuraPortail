<script lang="ts">
  import { calendarFeed, issueCalendarFeed, revokeCalendarFeed } from '#lib/api.ts';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import { stationTime } from '#lib/date.ts';
  import { t } from '#lib/i18n/index.ts';
  import type { Actions } from '#lib/sensitive.svelte.ts';

  let { actions }: { actions: Actions } = $props();
  let issuedAt = $state<string | null>(null);
  /** Montrée une fois : jamais relue du serveur. */
  let url = $state('');

  const load = async () => {
    issuedAt = (await calendarFeed()).issuedAt;
  };

  $effect(() => {
    void load();
  });

  const create = () =>
    actions.run(async () => {
      url = (await issueCalendarFeed()).url;
      await load();
    });

  const revoke = () =>
    actions.run(async () => {
      await revokeCalendarFeed();
      url = '';
      await load();
    });

  const copy = () =>
    actions.run(async () => {
      await navigator.clipboard.writeText(url);
    }, t('calendar.copied'));
</script>

<section class="card">
  <h2>{t('calendar.heading')}</h2>
  <p class="muted">{t('calendar.hint')}</p>
  <p>
    {issuedAt
      ? t('calendar.issued').replace('{date}', () => stationTime(issuedAt!).slice(0, 10))
      : t('calendar.none')}
  </p>
  {#if url}
    <p>{t('calendar.once')}</p>
    <div class="row">
      <input class="address" readonly value={url} aria-label={t('calendar.address')} />
      <button type="button" onclick={copy}>{t('calendar.copy')}</button>
    </div>
  {/if}
  <div class="row">
    {#if issuedAt}
      <ConfirmButton
        label={t('calendar.renew')}
        warning={t('calendar.renew_confirm')}
        disabled={actions.busy}
        onconfirm={create}
      />
      <ConfirmButton
        label={t('calendar.revoke')}
        warning={t('calendar.revoke_confirm')}
        disabled={actions.busy}
        onconfirm={revoke}
      />
    {:else}
      <button type="button" disabled={actions.busy} onclick={create}>{t('calendar.create')}</button>
    {/if}
  </div>
</section>

<style>
  .address {
    flex: 1 1 16rem;
  }
</style>
