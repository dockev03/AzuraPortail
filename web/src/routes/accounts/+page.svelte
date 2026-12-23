<script lang="ts">
  import Plus from '@lucide/svelte/icons/plus';
  import { invalidateAll } from '$app/navigation';
  import { page } from '$app/state';
  import { inviteUser, type Account, type Invitation } from '#lib/api.ts';
  import AccountCard from '#lib/components/AccountCard.svelte';
  import Empty from '#lib/components/Empty.svelte';
  import Messages from '#lib/components/Messages.svelte';
  import PageHeader from '#lib/components/PageHeader.svelte';
  import RoleEditor from '#lib/components/RoleEditor.svelte';
  import CodeForm from '#lib/CodeForm.svelte';
  import type { Grant } from '#lib/grants.ts';
  import { t } from '#lib/i18n/index.ts';
  import { Actions } from '#lib/sensitive.svelte.ts';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  const actions = new Actions();

  const filters = [
    { id: 'all', label: 'accounts.filter_all', keep: () => true },
    { id: 'active', label: 'accounts.filter_active', keep: (a: Account) => a.isActive },
    { id: 'disabled', label: 'accounts.filter_disabled', keep: (a: Account) => !a.isActive }
  ] as const;

  let filter = $state<(typeof filters)[number]['id']>('all');
  let inviting = $state(false);
  let email = $state('');
  let name = $state('');
  let grants = $state.raw<Grant[]>([]);
  let invitation = $state.raw<Invitation & { name: string }>();
  let copied = $state(false);

  const shown = $derived(data.accounts.filter(filters.find((f) => f.id === filter)!.keep));
  const disabled = $derived(data.accounts.filter((account) => !account.isActive).length);

  function show(issued: Invitation, person: string) {
    copied = false;
    invitation = { ...issued, name: person };
  }

  const invite = () =>
    actions.run(async () => {
      const issued = await inviteUser(email, name, grants);
      show(issued, name);
      email = name = '';
      grants = [];
      inviting = false;
      await invalidateAll();
    });

  async function copy(link: string) {
    try {
      await navigator.clipboard.writeText(link);
      copied = true;
    } catch {
      // Presse-papiers refusé : le lien reste affiché et sélectionnable.
    }
  }
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('accounts.heading'))}</title>
</svelte:head>

<main>
  <PageHeader
    title={t('accounts.heading')}
    subtitle={t('accounts.summary')
      .replace('{count}', () => String(data.accounts.length))
      .replace('{disabled}', () => String(disabled))}
  >
    <button type="button" aria-expanded={inviting} onclick={() => (inviting = !inviting)}>
      <Plus size={18} strokeWidth={1.5} aria-hidden="true" />
      {t('accounts.invite')}
    </button>
  </PageHeader>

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

  {#if invitation}
    <section class="card">
      <p role="status">{t('accounts.link').replace('{name}', () => invitation!.name)}</p>
      <p><code class="link">{invitation.link}</code></p>
      <div class="row">
        <button type="button" onclick={() => copy(invitation!.link)}>{t('accounts.copy')}</button>
        <button type="button" class="ghost" onclick={() => (invitation = undefined)}>
          {t('common.close')}
        </button>
        {#if copied}
          <span role="status">{t('accounts.copied')}</span>
        {/if}
      </div>
    </section>
  {/if}

  {#if inviting}
    <form
      class="card"
      onsubmit={(event) => {
        event.preventDefault();
        void invite();
      }}
    >
      <div class="grid">
        <label>
          {t('common.email')}
          <input type="email" required maxlength="254" bind:value={email} />
        </label>
        <label>{t('accounts.name')} <input required maxlength="200" bind:value={name} /></label>
      </div>
      <RoleEditor {grants} shows={data.shows} onchange={(next) => (grants = next)} />
      <p><button disabled={actions.busy}>{t('accounts.send')}</button></p>
    </form>
  {/if}

  <div class="row filters" role="group" aria-label={t('accounts.filter_label')}>
    {#each filters as item (item.id)}
      <button type="button" aria-pressed={filter === item.id} onclick={() => (filter = item.id)}>
        {t(item.label)} · {data.accounts.filter(item.keep).length}
      </button>
    {/each}
  </div>

  {#if shown.length === 0}
    <Empty text={t('accounts.empty')} />
  {:else}
    <ul class="list-plain">
      {#each shown as account (account.id)}
        <li>
          <AccountCard
            {account}
            shows={data.shows}
            {actions}
            self={account.id === data.session.userId}
            oninvitation={(issued) => show(issued, account.name)}
          />
        </li>
      {/each}
    </ul>
  {/if}
</main>

<style>
  .link {
    overflow-wrap: anywhere;
    user-select: all;
  }
</style>
