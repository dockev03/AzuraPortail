<script lang="ts">
  /* eslint-disable svelte/no-navigation-without-resolve -- fichiers servis par l'API, pas des pages */
  import type { Proof, ProofAiring } from '#lib/api.ts';
  import Empty from '#lib/components/Empty.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { airedAt, extractUrl, proofFileUrl } from '#lib/proof.ts';

  let { campaignId, proof }: { campaignId: string; proof: Proof } = $props();

  let playing = $state<string>();
  let failed = $state(false);

  const when = (airing: ProofAiring) => airedAt(airing) ?? t('proof.unknown');
  const mode = ({ isLive }: ProofAiring) =>
    isLive === null ? t('proof.unknown') : t(isLive ? 'proof.live' : 'proof.h24');

  function listen(id: string) {
    failed = false;
    playing = id;
  }
</script>

<h2>{t('proof.heading')}</h2>
<div class="card row">
  <a class="button ghost" href={proofFileUrl(campaignId, 'pdf')} download>{t('proof.pdf')}</a>
  <a class="button ghost" href={proofFileUrl(campaignId, 'csv')} download>{t('proof.csv')}</a>
  {#if !proof.isFinal}
    <span class="muted">{t('proof.provisional')}</span>
  {/if}
</div>

{#if proof.airings.length === 0}
  <Empty text={t('proof.empty')} />
{:else}
  {#if playing}
    <!-- Un seul lecteur : l'extrait n'est demandé qu'au clic. -->
    {#key playing}
      <!-- La lecture suit un clic sur « Écouter ». -->
      <!-- svelte-ignore a11y_autoplay -->
      <audio controls autoplay src={extractUrl(campaignId, playing)} onerror={() => (failed = true)}
      ></audio>
    {/key}
    {#if failed}
      <Notice kind="error">{t('proof.play_failed')}</Notice>
    {/if}
  {/if}
  <div class="card scroll">
    <table>
      <thead>
        <tr>
          <th scope="col">{t('proof.date')}</th>
          <th scope="col">{t('proof.spot')}</th>
          <th scope="col">{t('proof.mode')}</th>
          <th scope="col">{t('proof.listeners')}</th>
          {#if proof.canExtract}
            <th scope="col">{t('proof.extract')}</th>
          {/if}
        </tr>
      </thead>
      <tbody>
        {#each proof.airings as airing (airing.id)}
          <tr>
            <td>{when(airing)}</td>
            <td>{airing.spot}</td>
            <td>{mode(airing)}</td>
            <td>{airing.listeners ?? t('proof.unknown')}</td>
            {#if proof.canExtract}
              <td>
                {#if airing.hasExtract}
                  <button
                    type="button"
                    class="ghost"
                    aria-label={t('proof.listen_label').replace('{date}', () => when(airing))}
                    onclick={() => listen(airing.id)}
                  >
                    {t('proof.listen')}
                  </button>
                  <a
                    class="button ghost"
                    href={extractUrl(campaignId, airing.id, true)}
                    aria-label={t('proof.download_label').replace('{date}', () => when(airing))}
                    download
                  >
                    {t('proof.download')}
                  </a>
                {:else}
                  <span class="muted">{t('proof.unknown')}</span>
                {/if}
              </td>
            {/if}
          </tr>
        {/each}
      </tbody>
    </table>
  </div>
{/if}
<p class="muted">{t('proof.note_listeners')}</p>
