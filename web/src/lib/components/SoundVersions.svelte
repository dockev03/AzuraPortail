<script lang="ts">
  import type { Sound } from '#lib/api.ts';
  import { decimal } from '#lib/audio.ts';
  import Notice from '#lib/components/Notice.svelte';
  import SoundPlayer from '#lib/components/SoundPlayer.svelte';
  import { t } from '#lib/i18n/index.ts';

  interface Props {
    sound: Pick<Sound, 'id' | 'title' | 'versionId' | 'versions' | 'warnings' | 'canEdit'>;
    source?: string;
    disabled: boolean;
    onchoose: (versionId: string) => void;
  }

  let { sound, source, disabled, onchoose }: Props = $props();

  // Rien de choisi : on écoute la version retenue.
  let heard = $state<string>();
  const version = $derived(
    sound.versions.find((v) => v.id === (heard ?? sound.versionId)) ?? sound.versions[0]
  );
  const name = (origin: string) => t(origin === 'correction' ? 'sounds.after' : 'sounds.before');
  const measures = $derived(
    t('sounds.measures')
      .replace('{lufs}', () => decimal(version.lufs))
      .replace('{peak}', () => decimal(version.peakDb))
      .replace('{start}', () => decimal((version.leadingSilenceMs ?? 0) / 1000))
      .replace('{end}', () => decimal((version.trailingSilenceMs ?? 0) / 1000))
  );
</script>

<div class="versions">
  {#if sound.versions.length > 1}
    <div class="row">
      <div class="row filters" role="group" aria-label={t('sounds.versions')}>
        {#each sound.versions as candidate (candidate.id)}
          <button
            type="button"
            aria-pressed={candidate.id === version.id}
            onclick={() => (heard = candidate.id)}
          >
            {name(candidate.origin)}
          </button>
        {/each}
      </div>
      {#if version.id === sound.versionId}
        <span class="badge ok">{t('sounds.retained')}</span>
      {:else if sound.canEdit}
        <button type="button" class="ghost" {disabled} onclick={() => onchoose(version.id)}>
          {t(version.origin === 'correction' ? 'sounds.use_correction' : 'sounds.use_original')}
        </button>
      {/if}
    </div>
  {/if}

  <!-- Une version, un lecteur : changer de version arrête l'écoute en cours. -->
  {#key version.id}
    <SoundPlayer {sound} {version} {source} />
  {/key}
  <small class="muted">{measures}</small>

  {#if sound.warnings.length > 0}
    <Notice kind="warning">
      {#each sound.warnings as warning (warning)}
        <div>{t(`sounds.warning_${warning}`)}</div>
      {/each}
    </Notice>
  {/if}
</div>

<style>
  .versions {
    display: grid;
    flex: 1 1 100%;
    gap: 0.5rem;
    min-width: 0;
  }
</style>
