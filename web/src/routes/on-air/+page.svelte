<script lang="ts">
  import { onAirView, type OnAirView } from '#lib/api.ts';
  import AlertStatus from '#lib/components/AlertStatus.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import { t } from '#lib/i18n/index.ts';
  import {
    ageNow,
    ageText,
    COLLECTION_STALE_AFTER,
    componentTone,
    encoderFlags,
    isStale,
    stationTime,
    watchedRows,
    WATCH_STALE_AFTER
  } from '#lib/on-air.ts';

  let view = $state<OnAirView>();
  let receivedAt = $state(0);
  let now = $state(Date.now());
  let failed = $state(false);

  $effect(() => {
    const read = () =>
      onAirView()
        .then((value) => {
          view = value;
          receivedAt = now = Date.now();
          failed = false;
        })
        .catch(() => (failed = true));
    void read();
    const poll = setInterval(() => void read(), 15000);
    const tick = setInterval(() => (now = Date.now()), 1000);
    return () => {
      clearInterval(poll);
      clearInterval(tick);
    };
  });

  const age = (seconds: number | null) => ageNow(seconds, receivedAt, now);
  // La réponse elle-même vieillit : direct, grille et plan en dépendent.
  const outdated = $derived(isStale(age(0)));
  const queueOld = $derived(!view?.isLive && isStale(age(view?.queueAgeSeconds ?? null)));
  const trackAge = $derived(view?.track ? age(view.track.ageSeconds) : null);
</script>

<PageHeader title={t('on_air.heading')} subtitle={t('on_air.subtitle')} />

{#if failed}
  <p class="badge wait" role="alert">{t('on_air.unreachable')}</p>
{/if}

{#if view === undefined}
  {#if !failed}
    <p class="muted">{t('on_air.loading')}</p>
  {/if}
{:else}
  <section class="card">
    {#if view.track === null}
      <h2>{t('on_air.current')}</h2>
      <p class="muted">{t('on_air.no_track')}</p>
    {:else}
      <h2>{t(isStale(trackAge) ? 'on_air.last_known' : 'on_air.current')}</h2>
      {#if isStale(trackAge)}
        <p class="badge wait">{t('on_air.old')} : {ageText(trackAge, t)}</p>
      {/if}
      <p class={{ muted: isStale(trackAge) }}>
        <strong>{view.track.title ?? t('on_air.untitled')}</strong>
        {view.track.artist ?? ''}
      </p>
      <p class="muted">
        {t(isStale(trackAge) ? 'on_air.listeners_then' : 'on_air.listeners')} : {view.track
          .listeners}
      </p>
    {/if}
    <p>
      {#if view.isLive === null || outdated}
        <span class="badge wait">{t('on_air.mode_unknown')}</span>
      {:else}
        <span class={['badge', { ok: view.isLive }]}>
          {t(view.isLive ? 'on_air.live' : 'on_air.automated')}
        </span>
      {/if}
    </p>
    {#if view.programme && !outdated}
      <p>
        {t('on_air.programme')} :
        <strong>{view.programme.show ?? t(`schedule.kind_${view.programme.kind}`)}</strong>
        <span class="muted">
          {stationTime(view.programme.start)} – {stationTime(view.programme.end)}
        </span>
      </p>
    {/if}
  </section>

  <section class="card">
    <h2>{t('on_air.upcoming')}</h2>
    {#if view.isLive}
      <p class="muted">{t('on_air.queue_live')}</p>
    {:else if queueOld}
      <p class="badge wait">{t('on_air.queue_old')} : {ageText(age(view.queueAgeSeconds), t)}</p>
    {/if}
    <ol class={['list-plain', { muted: outdated || queueOld }]}>
      {#each view.upcoming as item, index (index)}
        <li class="row">
          <strong>{stationTime(item.at)}</strong>
          {#if item.source === 'planned'}
            <span class="badge wait">{t('on_air.planned')}</span>
            <span>{t(`on_air.kind_${item.kind!}`)}{item.show ? ` · ${item.show}` : ''}</span>
          {:else}
            <span>{item.title ?? t('on_air.untitled')}</span>
            <span class="muted">{item.artist ?? ''}</span>
          {/if}
        </li>
      {:else}
        <li class="muted">{t('on_air.upcoming_empty')}</li>
      {/each}
    </ol>
  </section>

  {#if view.studio}
    <section class="card">
      <h2>{t('alert.heading')}</h2>
      <ul class="list-plain">
        {#each view.studio.alerts as alert (alert.id)}
          <li class="row">
            <strong>{alert.at.slice(0, 5)}</strong>
            <span>{alert.label}</span>
            <AlertStatus {alert} />
          </li>
        {:else}
          <li class="muted">{t('alert.empty')}</li>
        {/each}
      </ul>
    </section>
    <section class="card">
      <h2>{t('on_air.markers')}</h2>
      <ul class="list-plain">
        {#each view.studio.markers as marker, index (index)}
          <li class="row">
            <strong>{stationTime(marker.at)}</strong>
            <span>{marker.label ?? t('on_air.marker_unnamed')}</span>
            <span class="muted">{marker.device}</span>
          </li>
        {:else}
          <li class="muted">{t('on_air.markers_empty')}</li>
        {/each}
      </ul>
    </section>
  {/if}

  {#if view.supervision}
    {const supervision = $derived(view.supervision)}
    {const collectionLate = $derived(
      isStale(age(supervision.collectionAgeSeconds), COLLECTION_STALE_AFTER)
    )}
    <section class="card">
      <h2>{t('on_air.supervision')}</h2>
      {#if isStale(age(supervision.checkAgeSeconds), WATCH_STALE_AFTER)}
        <p class="badge wait">
          {t('on_air.watch_stopped')} : {ageText(age(supervision.checkAgeSeconds), t)}
        </p>
      {/if}
      <ul class="list-plain">
        {#each [['on_air.azuracast', supervision.azuraCast], ['on_air.plugin', supervision.plugin]] as const as [label, service] (label)}
          {const ok = $derived(service.ok && !isStale(age(service.ageSeconds)))}
          <li class="row">
            <span>{t(label)}{service.version ? ` ${service.version}` : ''}</span>
            <span class={['badge', ok ? 'ok' : 'wait']}>
              {t(ok ? 'on_air.ok' : 'on_air.down')}
            </span>
            <span class="muted">{ageText(age(service.ageSeconds), t)}</span>
          </li>
        {/each}
        <li class="row">
          <span>{t('on_air.collection')}</span>
          <span class={['badge', collectionLate ? 'wait' : 'ok']}>
            {ageText(age(supervision.collectionAgeSeconds), t)}
          </span>
          {#if supervision.gapAgeSeconds !== null}
            <span class="badge wait">
              {t('on_air.gap')} : {ageText(age(supervision.gapAgeSeconds), t)}
            </span>
          {/if}
        </li>
        <li class="row">
          <span>{t('on_air.plan')}</span>
          <span class="muted">{ageText(age(supervision.planSentAgeSeconds), t)}</span>
          {#if supervision.planPending}
            <span class="badge wait">{t('on_air.plan_pending')}</span>
          {/if}
        </li>
        {#each supervision.devices as device (device.name)}
          <li class="row">
            <span>{device.name}</span>
            <span class="muted">{t(`on_air.device_${device.kind}`)}</span>
            <span class="muted">{t('on_air.seen')} {ageText(age(device.ageSeconds), t)}</span>
          </li>
        {/each}
        {#each watchedRows(supervision.components) as row (row.component)}
          <li class="row">
            <span>{t(`on_air.component_${row.component}`)}</span>
            <span class={['badge', componentTone(row, view.isLive)]}>
              {t(row.reason ? `on_air.reason_${row.reason}` : 'on_air.fine')}
            </span>
            {#if row.value !== null}
              <span class="muted">{row.value} %</span>
            {/if}
            {#if row.alerted}
              <span class="badge wait">{t('on_air.alerted')}</span>
            {/if}
          </li>
        {/each}
        {#each supervision.encoders as encoder (encoder.name)}
          <li class="row">
            <span>{encoder.name}{encoder.version ? ` ${encoder.version}` : ''}</span>
            {#each encoderFlags(encoder) as flag (flag)}
              <span class="muted">{t(flag)}</span>
            {/each}
            {#if encoder.online && encoder.lufs !== null}
              <span class="muted">{encoder.lufs.toFixed(1)} LUFS</span>
            {/if}
          </li>
        {/each}
        {#if supervision.desk}
          <li class="row">
            <span>{t('on_air.desk')}</span>
            <span class="muted">
              {t(supervision.desk.micOpen ? 'on_air.mic_open' : 'on_air.mic_closed')}
            </span>
            {#if supervision.desk.title}
              <span class="muted">{supervision.desk.title} {supervision.desk.artist ?? ''}</span>
            {/if}
          </li>
        {/if}
      </ul>
    </section>
  {/if}
{/if}

<style>
  h2 {
    margin-block-start: 0;
  }
</style>
