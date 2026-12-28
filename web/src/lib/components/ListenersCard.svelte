<script lang="ts">
  import { resolve } from '$app/paths';
  import { onAirView, type OnAirView } from '#lib/api.ts';
  import { t } from '#lib/i18n/index.ts';

  /** `null` : diffusion injoignable. */
  let view = $state.raw<OnAirView | null>();

  $effect(() => {
    const read = () =>
      onAirView()
        .then((value) => (view = value))
        .catch(() => (view = null));
    void read();
    const timer = setInterval(() => void read(), 15_000);
    return () => clearInterval(timer);
  });
</script>

<!-- Donnée d'antenne en direct : aucune animation (UI.md). -->
<section class="card">
  <h2>{t('home.listeners')}</h2>
  {#if view === undefined}
    <p class="muted" role="status">{t('history.loading')}</p>
  {:else if !view?.track}
    <p class="muted">{t('home.listeners_none')}</p>
  {:else}
    <span class="figure">{view.track.listeners}</span>
    <p>
      <strong>{view.track.title}</strong>
      <span class="muted">{view.track.artist}</span>
    </p>
    {#if view.programme?.show}
      <p class="badge">{view.programme.show}</p>
    {/if}
  {/if}
  <p><a href={resolve('/on-air')}>{t('on_air.heading')} →</a></p>
</section>

<style>
  section {
    margin-block: 0;
  }

  p span {
    display: block;
  }
</style>
