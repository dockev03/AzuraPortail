<script lang="ts">
  import FileCheck from '@lucide/svelte/icons/file-check';
  import Upload from '@lucide/svelte/icons/upload';
  import X from '@lucide/svelte/icons/x';
  import { fileSize } from '#lib/files.ts';
  import { t } from '#lib/i18n/index.ts';

  interface Props {
    label: string;
    hint?: string;
    accept: string;
    multiple?: boolean;
    disabled?: boolean;
    /** En bouton, là où une grande zone prendrait trop de place. */
    compact?: boolean;
    /** Le fichier attend l'enregistrement du formulaire : on peut le retirer. */
    removable?: boolean;
    /** La page suit déjà ses envois : inutile de répéter les noms ici. */
    silent?: boolean;
    /** Le champ lui-même : la page lit ses fichiers et le vide si elle les envoie tout de suite. */
    onchange: (input: HTMLInputElement) => void;
  }

  let {
    label,
    hint,
    accept,
    multiple = false,
    disabled = false,
    compact = false,
    removable = false,
    silent = false,
    onchange
  }: Props = $props();

  let input = $state<HTMLInputElement>();
  let over = $state(false);
  let chosen = $state.raw<{ name: string; size: number }[]>([]);

  function changed() {
    // Relu avant que la page ne vide le champ.
    chosen = [...(input?.files ?? [])].map(({ name, size }) => ({ name, size }));
    if (input) onchange(input);
  }

  function drop(event: DragEvent) {
    event.preventDefault();
    over = false;
    const files = event.dataTransfer?.files;
    if (disabled || !input || !files?.length) return;
    const kept = new DataTransfer();
    for (const file of multiple ? files : [files[0]!]) kept.items.add(file);
    input.files = kept.files;
    changed();
  }

  function clear() {
    if (input) input.value = '';
    changed();
  }
</script>

<div class="picker">
  <label
    class={['drop', { over, compact, disabled }]}
    ondragover={(event) => {
      event.preventDefault();
      over = !disabled;
    }}
    ondragleave={() => (over = false)}
    ondrop={drop}
  >
    <span class="bubble" aria-hidden="true">
      <Upload size={compact ? 18 : 28} strokeWidth={1.5} />
    </span>
    <strong>{label}</strong>
    {#if !compact}
      <span class="muted">{t(multiple ? 'files.drop_many' : 'files.drop_one')}</span>
      <span class="button" aria-hidden="true">
        {t(multiple ? 'files.choose_many' : 'files.choose_one')}
      </span>
    {/if}
    {#if hint}
      <small class="muted">{hint}</small>
    {/if}
    <input bind:this={input} type="file" {accept} {multiple} {disabled} onchange={changed} />
  </label>

  {#if chosen.length > 0 && !silent}
    <ul>
      {#each chosen as file, i (i)}
        <li>
          <FileCheck size={18} strokeWidth={1.5} aria-hidden="true" />
          <span class="name">{file.name}</span>
          <span class="muted">{fileSize(file.size)}</span>
          {#if removable}
            <button type="button" class="ghost" onclick={clear}>
              <X size={16} aria-hidden="true" />
              {t('files.remove')}
            </button>
          {/if}
        </li>
      {/each}
    </ul>
  {/if}
</div>

<style>
  .picker {
    min-width: 0;
  }

  .drop {
    position: relative;
    align-items: center;
    gap: 0.4rem;
    padding: calc(var(--space) * 1.5) var(--space);
    border: 2px dashed color-mix(in srgb, var(--color-primary) 45%, transparent);
    border-radius: var(--radius-card);
    background: color-mix(in srgb, var(--color-primary) 5%, var(--surface-1));
    cursor: pointer;
    text-align: center;
    transition:
      background-color 180ms ease,
      border-color 180ms ease,
      transform 180ms ease;
  }

  .drop:hover,
  .over {
    border-color: var(--color-primary-strong);
    background: var(--color-primary-soft);
  }

  .over {
    transform: scale(1.015);
  }

  .compact {
    flex-direction: row;
    gap: 0.6rem;
    padding: 0.4rem 1rem 0.4rem 0.4rem;
    border-width: 1px;
    border-radius: var(--radius-control);
  }

  .disabled {
    cursor: default;
    opacity: 0.6;
  }

  .bubble {
    display: grid;
    place-items: center;
    width: 4rem;
    height: 4rem;
    border-radius: 50%;
    background: var(--surface-1);
    box-shadow: 0 8px 20px color-mix(in srgb, var(--color-primary) 20%, transparent);
    color: var(--color-accent-text);
    transition: transform 250ms cubic-bezier(0.2, 1.6, 0.4, 1);
  }

  .compact .bubble {
    width: 2rem;
    height: 2rem;
  }

  .drop:hover .bubble,
  .over .bubble {
    transform: translateY(-4px);
  }

  /* Le champ reste là pour le clavier et le lecteur d'écran. */
  input {
    position: absolute;
    width: 1px;
    height: 1px;
    min-height: 0;
    padding: 0;
    opacity: 0;
  }

  .drop:has(input:focus-visible) {
    outline: 2px solid var(--color-accent-text);
    outline-offset: 2px;
  }

  ul {
    padding: 0;
    margin: 0.5rem 0 0;
    list-style: none;
  }

  li {
    display: flex;
    align-items: center;
    gap: 0.5rem;
    animation: arrive 300ms ease-out;
  }

  .name {
    flex: 1;
    min-width: 0;
    overflow-wrap: anywhere;
  }

  @keyframes arrive {
    from {
      opacity: 0;
      transform: translateY(-6px);
    }
  }
</style>
