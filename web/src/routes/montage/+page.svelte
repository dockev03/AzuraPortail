<script lang="ts">
  import { invalidateAll } from '$app/navigation';
  import { page } from '$app/state';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import MontageCard from '#lib/components/MontageCard.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();

  // Le rendu se prépare en arrière-plan : on relit tant qu'on l'attend.
  $effect(() => {
    if (!data.tasks.some((task) => task.renderStatus === 'processing')) return;
    const timer = setTimeout(() => void invalidateAll(), 3000);
    return () => clearTimeout(timer);
  });
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('montage.heading'))}</title>
</svelte:head>

<main>
  <PageHeader
    title={t('montage.heading')}
    subtitle={t('montage.summary').replace('{count}', () => String(data.tasks.length))}
  />

  <Messages {actions} />

  {#if data.tasks.length === 0}
    <Empty text={t('montage.empty')} />
  {:else}
    <ul class="list-plain">
      {#each data.tasks as task (task.id)}
        <MontageCard {task} {actions} />
      {/each}
    </ul>
  {/if}
</main>
