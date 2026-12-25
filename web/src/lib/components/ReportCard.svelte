<script lang="ts">
  import Download from '@lucide/svelte/icons/download';
  import type { AdReport } from '#lib/api.ts';
  import Empty from '#lib/components/Empty.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { extractUrl, stationStamp } from '#lib/report.ts';

  let { report }: { report: AdReport } = $props();
  // Un seul lecteur : le son n’est demandé qu’à l’écoute.
  let listening = $state('');
</script>

<h2>{t('report.heading')}</h2>
<div class="card row">
  <span>{t('report.aired').replace('{count}', () => String(report.aired))}</span>
  <span class="muted">{t('report.missed').replace('{count}', () => String(report.missed))}</span>
  <a href="/api/campaigns/{report.campaignId}/report/pdf" rel="external" download>
    {t('report.pdf')}
  </a>
  <a href="/api/campaigns/{report.campaignId}/report/csv" rel="external" download>
    {t('report.csv')}
  </a>
</div>

{#if report.lines.length === 0}
  <Empty text={t('report.empty')} />
{:else}
  <p class="muted">{t('report.note')}</p>
  {#if listening}
    {#key listening}
      <!-- Lancé par le clic sur « Écouter » ; un refus du navigateur laisse le bouton du lecteur. -->
      <audio
        controls
        src={extractUrl(report.campaignId, listening)}
        {@attach (player) => void player.play().catch(() => {})}
      ></audio>
    {/key}
  {/if}
  <div class="card scroll">
    <table>
      <thead>
        <tr>
          <th>{t('report.when')}</th>
          <th>{t('report.spot')}</th>
          <th>{t('report.origin')}</th>
          <th>{t('report.listeners')}</th>
          <th>{t('report.extract')}</th>
        </tr>
      </thead>
      <tbody>
        {#each report.lines as line (line.placementId)}
          <tr>
            <td>{stationStamp(line.start)}</td>
            <td>{line.spot}</td>
            <td>{t(`report.origin_${line.origin}`)}</td>
            <td>{line.listeners ?? t('report.unavailable')}</td>
            <td>
              {#if line.hasExtract}
                <button type="button" class="ghost" onclick={() => (listening = line.placementId)}>
                  {t('report.listen')}
                </button>
                <a
                  href={extractUrl(report.campaignId, line.placementId, true)}
                  rel="external"
                  download
                  aria-label={t('report.download').replace('{at}', () => stationStamp(line.start))}
                >
                  <Download size={18} strokeWidth={1.5} aria-hidden="true" />
                </a>
              {:else}
                <span class="muted">{t('report.unavailable')}</span>
              {/if}
            </td>
          </tr>
        {/each}
      </tbody>
    </table>
  </div>
{/if}
