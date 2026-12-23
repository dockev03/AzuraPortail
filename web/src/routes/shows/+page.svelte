<script lang="ts">
  import Pencil from '@lucide/svelte/icons/pencil';
  import Plus from '@lucide/svelte/icons/plus';
  import { invalidateAll } from '$app/navigation';
  import { page } from '$app/state';
  import { saveShow, type Show } from '#lib/api.ts';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();

  /** Émission en cours de saisie ; `id` nul : nouvelle. */
  let form = $state<{ id: string | null; name: string; colored: boolean; color: string }>();

  // La couleur proposée est celle de la station : aucune n'est écrite dans le code.
  const stationColor = () =>
    getComputedStyle(document.documentElement)
      .getPropertyValue('--color-primary')
      .trim()
      .toLowerCase();

  function edit(show?: Show) {
    form = {
      id: show?.id ?? null,
      name: show?.name ?? '',
      colored: !!show?.color,
      color: show?.color?.toLowerCase() ?? stationColor()
    };
  }

  const save = () =>
    actions.run(async () => {
      const { id, name, colored, color } = form!;
      await saveShow(id, name, colored ? color : null);
      form = undefined;
      await invalidateAll();
    }, t('shows.saved'));

  // Couleur venue des données : posée par le script, permis par une CSP stricte.
  const paint = (color: string | null) => (element: HTMLElement) => {
    element.style.background = color ?? '';
  };
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('shows.heading'))}</title>
</svelte:head>

<main>
  <PageHeader
    title={t('shows.heading')}
    subtitle={t('shows.summary').replace('{count}', () => String(data.shows.length))}
  >
    <button type="button" onclick={() => edit()}>
      <Plus size={18} strokeWidth={1.5} aria-hidden="true" />
      {t('shows.add')}
    </button>
  </PageHeader>

  <Messages {actions} />

  {#if form}
    <form
      class="card row"
      onsubmit={(event) => {
        event.preventDefault();
        void save();
      }}
    >
      <label>{t('shows.name')} <input required maxlength="200" bind:value={form.name} /></label>
      <label class="check">
        <input type="checkbox" bind:checked={form.colored} />
        {t('shows.use_color')}
      </label>
      {#if form.colored}
        <label>{t('shows.color')} <input type="color" bind:value={form.color} /></label>
      {/if}
      <button disabled={actions.busy}>{t('common.save')}</button>
      <button type="button" class="ghost" onclick={() => (form = undefined)}>
        {t('common.cancel')}
      </button>
    </form>
  {/if}

  {#if data.shows.length === 0}
    <Empty text={t('shows.empty')} />
  {:else}
    <ul class="list-plain grid">
      {#each data.shows as show (show.id)}
        <li class="card row">
          <span class="avatar-letter" aria-hidden="true" {@attach paint(show.color)}></span>
          <strong>{show.name}</strong>
          <button type="button" class="ghost edit" onclick={() => edit(show)}>
            <Pencil size={16} strokeWidth={1.5} aria-hidden="true" />
            {t('common.edit')}
          </button>
        </li>
      {/each}
    </ul>
  {/if}
</main>

<style>
  .edit {
    margin-inline-start: auto;
  }
</style>
