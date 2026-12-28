<script lang="ts">
  import Scissors from '@lucide/svelte/icons/scissors';
  import type { Sound, SoundVersion } from '#lib/api.ts';
  import { decimal } from '#lib/audio.ts';
  import type { SoundEdit } from '#lib/edits.ts';
  import Notice from '#lib/components/Notice.svelte';
  import SoundEditor from '#lib/components/SoundEditor.svelte';
  import SoundPlayer from '#lib/components/SoundPlayer.svelte';
  import { t } from '#lib/i18n/index.ts';

  interface Props {
    sound: Pick<
      Sound,
      'id' | 'title' | 'versionId' | 'versions' | 'warnings' | 'canEdit' | 'editStatus'
    >;
    /** Route du son. Un spot ou un jingle a la sienne. */
    base?: string;
    disabled: boolean;
    onchoose: (versionId: string) => void;
    onedit: (edit: SoundEdit) => void;
    /** Refus du serveur : à montrer dans l'éditeur, qui recouvre la page. */
    error?: string;
  }

  let {
    sound,
    base = `/api/sounds/${sound.id}`,
    disabled,
    onchoose,
    onedit,
    error
  }: Props = $props();

  let editing = $state(false);
  /** Derniers points envoyés : un échec ne les fait pas perdre. */
  let sent = $state.raw<SoundEdit>();
  const original = $derived(sound.versions[0]);
  const saved = $derived(sound.versions.findLast((v) => v.edit)?.edit ?? null);

  // Rien de choisi : on écoute la version retenue.
  let heard = $state<string>();
  const version = $derived(
    sound.versions.find((v) => v.id === heard) ??
      sound.versions.find((v) => v.id === sound.versionId) ??
      sound.versions[0]
  );
  // Deux découpes peuvent se suivre : celle qui a servi reste.
  const edits = $derived(sound.versions.filter((v) => v.origin === 'edit'));
  const montages = $derived(sound.versions.filter((v) => v.origin === 'montage'));
  const numbered = (label: string, all: SoundVersion[], candidate: SoundVersion) =>
    all.length > 1 ? `${label} ${all.indexOf(candidate) + 1}` : label;
  const name = (candidate: SoundVersion) =>
    candidate.origin === 'montage'
      ? numbered(t('montage.heading'), montages, candidate)
      : candidate.origin === 'edit'
        ? numbered(t('sounds.edited'), edits, candidate)
        : t(candidate.origin === 'correction' ? 'sounds.after' : 'sounds.before');
  const use = (origin: SoundVersion['origin']) =>
    t(
      origin === 'edit' || origin === 'montage'
        ? 'sounds.use_edit'
        : origin === 'correction'
          ? 'sounds.use_correction'
          : 'sounds.use_original'
    );

  // L'éditeur se ferme quand la demande est acceptée, et le résultat est proposé à l'écoute dès qu'il est prêt.
  let wasRendering = false;
  $effect(() => {
    const rendering = sound.editStatus === 'rendering';
    if (rendering) editing = false;
    else if (wasRendering && !sound.editStatus) heard = edits.at(-1)?.id;
    wasRendering = rendering;
  });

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
            {name(candidate)}
          </button>
        {/each}
      </div>
      {#if version.id === sound.versionId}
        <span class="badge ok">{t('sounds.retained')}</span>
      {:else if sound.canEdit}
        <button type="button" class="ghost" {disabled} onclick={() => onchoose(version.id)}>
          {use(version.origin)}
        </button>
      {/if}
    </div>
  {/if}

  <!-- Une version, un lecteur : changer de version arrête l'écoute en cours. -->
  {#key version.id}
    <SoundPlayer {sound} {version} source="{base}/preview" />
  {/key}
  <small class="muted">{measures}</small>

  {#if sound.warnings.length > 0}
    <Notice kind="warning">
      {#each sound.warnings as warning (warning)}
        <div>{t(`sounds.warning_${warning}`)}</div>
      {/each}
    </Notice>
  {/if}

  {#if sound.canEdit}
    {#if sound.editStatus === 'failed'}
      <Notice kind="error">{t('sounds.edit_failed')}</Notice>
    {/if}
    {#if sound.editStatus === 'rendering'}
      <div><span class="badge wait" role="status">{t('sounds.edit_rendering')}</span></div>
    {:else if editing}
      <SoundEditor
        {base}
        title={sound.title}
        {original}
        {saved}
        initial={sound.editStatus === 'failed' ? (sent ?? saved) : saved}
        {disabled}
        {error}
        onsave={(edit) => {
          sent = edit;
          onedit(edit);
        }}
        onclose={() => (editing = false)}
      />
    {:else}
      <div>
        <button type="button" class="ghost" {disabled} onclick={() => (editing = true)}>
          <Scissors size={18} strokeWidth={1.5} aria-hidden="true" />
          {t('sounds.edit')}
        </button>
      </div>
    {/if}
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
