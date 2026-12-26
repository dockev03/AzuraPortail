<script lang="ts">
  import { invalidateAll } from '$app/navigation';
  import { page } from '$app/state';
  import { bookStudio, cancelBooking } from '#lib/api.ts';
  import CalendarCard from '#lib/components/CalendarCard.svelte';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { period } from '#lib/planning.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();

  let date = $state('');
  let from = $state('14:00');
  let to = $state('15:00');
  let reason = $state('');

  function book(event: SubmitEvent) {
    event.preventDefault();
    void actions.run(async () => {
      await bookStudio(date, `${from}:00`, `${to}:00`, reason);
      reason = '';
      await invalidateAll();
    }, t('studio.booked'));
  }

  const cancel = (id: string) =>
    actions.run(async () => {
      await cancelBooking(id);
      await invalidateAll();
    });
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('studio.heading'))}</title>
</svelte:head>

<main>
  <PageHeader title={t('studio.heading')} subtitle={t('studio.subtitle')} />

  <Messages {actions} />

  {#if data.studio.canBook}
    <section class="card">
      <h2>{t('studio.book')}</h2>
      <p class="muted">{t('studio.hint')}</p>
      <form class="row" onsubmit={book}>
        <label>
          {t('studio.date')}
          <input type="date" required bind:value={date} />
        </label>
        <label>
          {t('studio.from')}
          <input type="time" required step="900" bind:value={from} />
        </label>
        <label>
          {t('studio.to')}
          <input type="time" required step="900" bind:value={to} />
        </label>
        <label class="reason">
          {t('studio.reason')}
          <input required maxlength="200" bind:value={reason} />
        </label>
        <button type="submit" disabled={actions.busy}>{t('studio.book')}</button>
      </form>
    </section>
  {/if}

  {#if data.studio.bookings.length === 0}
    <Empty text={t('studio.none')} />
  {:else}
    <ul class="list-plain">
      {#each data.studio.bookings as booking (booking.id)}
        <li class="card row">
          <strong>{period(booking.start, booking.end)}</strong>
          <span>{booking.name}</span>
          <span class="muted">{booking.reason}</span>
          {#if booking.conflict}
            <span class="badge wait">{t('studio.conflict')}</span>
          {/if}
          {#if booking.canCancel}
            <ConfirmButton
              label={t('studio.cancel')}
              warning={t('studio.cancel_confirm')}
              disabled={actions.busy}
              onconfirm={() => cancel(booking.id)}
            />
          {/if}
        </li>
      {/each}
    </ul>
  {/if}

  <CalendarCard {actions} />
</main>

<style>
  .reason {
    flex: 1 1 16rem;
  }
</style>
