<script lang="ts">
  import { invalidateAll } from '$app/navigation';
  import { page } from '$app/state';
  import CodeForm from '#lib/CodeForm.svelte';
  import { confirmAdRule, saveAdRule } from '#lib/api.ts';
  import Messages from '#lib/components/Messages.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import SectorRuleCard from '#lib/components/SectorRuleCard.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();

  const act = (action: () => Promise<unknown>, done: string) =>
    actions.run(async () => {
      await action();
      await invalidateAll();
    }, done);
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('ad_rules.heading'))}</title>
</svelte:head>

<main>
  <PageHeader title={t('ad_rules.heading')} subtitle={t('ad_rules.summary')} />

  <Messages {actions} />

  {#if actions.waiting}
    <div class="card">
      <CodeForm
        label={t('otp.prompt_sensitive')}
        onsubmit={actions.resume}
        oncancel={actions.cancel}
      />
    </div>
  {/if}

  <ul class="list-plain">
    {#each data.rules as rule (`${rule.sector} ${JSON.stringify(rule)}`)}
      <SectorRuleCard
        {rule}
        canEdit={data.canEdit}
        disabled={actions.busy}
        onsave={(change) => act(() => saveAdRule(rule.sector, change), t('ad_rules.saved'))}
        onconfirm={() => act(() => confirmAdRule(rule.sector), t('ad_rules.saved'))}
      />
    {/each}
  </ul>
</main>
