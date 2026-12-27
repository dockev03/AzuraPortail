<script lang="ts">
  import { resolve } from '$app/paths';
  import { onAir, type Dashboard, type OnAir } from '#lib/api.ts';
  import { t } from '#lib/i18n/index.ts';
  import { actionQuery, localTime } from '#lib/segments.ts';

  let { board }: { board: Dashboard } = $props();

  const blocks = $derived(
    (
      [
        ['toApprove', board.toApprove],
        ['toProvide', board.toProvide],
        ['emptySlots', board.emptySlots]
      ] as const
    ).filter(([, lines]) => lines !== null)
  );

  /** `null` : diffusion injoignable. */
  let current = $state<OnAir | null>();

  // Relu toutes les 15 s, sans retarder le reste de la page.
  $effect(() => {
    const read = () =>
      onAir()
        .then((value) => (current = value))
        .catch(() => (current = null));
    void read();
    const timer = setInterval(() => void read(), 15000);
    return () => clearInterval(timer);
  });
</script>

{#if current !== undefined}
  <section class="card row" aria-live="polite">
    <h2>{t('dashboard.on_air')}</h2>
    {#if current === null}
      <span class="muted">{t('dashboard.on_air_unknown')}</span>
    {:else}
      {#if current.isLive}
        <span class="badge ok">{t('dashboard.live')}</span>
      {/if}
      <strong>{current.title ?? t('dashboard.on_air_nothing')}</strong>
      {#if current.artist}
        <span class="muted">{current.artist}</span>
      {/if}
    {/if}
  </section>
{/if}

{#each blocks as [name, lines] (name)}
  <section class="card" id={name}>
    <h2>{t(`dashboard.${name}`)}</h2>
    <ul class="list-plain">
      {#each lines! as line (`${line.segmentId ?? line.slotId}|${line.date}`)}
        <li>
          <a class="row" href={resolve(`/segments${actionQuery(line)}`)}>
            <strong>{localTime(line.date, line.time)}</strong>
            <span>{line.show}</span>
            {#if line.title}
              <span>{line.title}</span>
            {/if}
            {#if line.status === 'rejected' || line.status === 'expired'}
              <span class="badge wait">{t(`segments.state_${line.status}`)}</span>
            {/if}
          </a>
        </li>
      {:else}
        <li class="muted">{t(`dashboard.${name}_empty`)}</li>
      {/each}
    </ul>
  </section>
{/each}

<style>
  h2 {
    margin-block-start: 0;
  }

  section.row h2 {
    margin: 0;
  }
</style>
