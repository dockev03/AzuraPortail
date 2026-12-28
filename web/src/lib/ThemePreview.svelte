<script lang="ts">
  import { t } from '#lib/i18n/index.ts';

  let { variables, label }: { variables: Record<string, string>; label: string } = $props();

  // Les variables du brouillon ne valent que dans ce cadre. Posées par le script : permis par une CSP stricte.
  function apply(element: HTMLElement) {
    for (const [name, value] of Object.entries(variables)) element.style.setProperty(name, value);
  }
</script>

<figure {@attach apply}>
  <figcaption>{label}</figcaption>
  <div class="rail">
    <span class="dot"></span>
  </div>
  <div class="content">
    <div class="featured">{t('station.preview.card')}</div>
    <div class="card">
      <p>{t('station.preview.text')}</p>
      <p class="muted">{t('station.preview.text')}</p>
      <p class="link">{t('station.preview.link')}</p>
      <span class="badge">● {t('station.preview.badge')}</span>
      <span class="button">{t('station.preview.button')}</span>
    </div>
  </div>
</figure>

<style>
  figure {
    display: grid;
    grid-template-columns: auto 1fr;
    gap: var(--space);
    margin: 0;
    padding: var(--space);
    border-radius: var(--radius-card);
    background: var(--bg);
    color: var(--text);
  }

  figcaption {
    grid-column: 1 / -1;
    font-weight: bold;
  }

  .rail {
    width: 2.5rem;
    padding-block: var(--space);
    border-radius: var(--radius-block);
    background: var(--surface-1);
    text-align: center;
  }

  .dot {
    display: inline-block;
    width: 1.5rem;
    height: 1.5rem;
    border-radius: 50%;
    background: var(--color-primary);
  }

  .content {
    display: grid;
    gap: var(--space);
  }

  .featured {
    padding: var(--space);
    border-radius: var(--radius-card);
    background: linear-gradient(135deg, var(--tile-1-from), var(--tile-1-to));
    color: var(--on-primary);
  }

  .card p {
    margin-block: 0 0.5em;
  }

  .muted {
    color: var(--text-muted);
  }

  .link {
    color: var(--color-accent-text);
    text-decoration: underline;
  }

  .badge {
    margin-inline-end: var(--space);
    padding: 0.2em 0.6em;
    border-radius: var(--radius-control);
    background: var(--color-primary-soft);
  }

  .button {
    display: inline-block;
    min-height: var(--control-height);
    padding-inline: 0.75em;
    border: 1px solid var(--text-muted);
    border-radius: var(--radius-control);
    background: var(--color-secondary);
    color: var(--on-secondary);
    line-height: var(--control-height);
  }
</style>
