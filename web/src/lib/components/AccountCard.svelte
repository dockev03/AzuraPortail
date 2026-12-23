<script lang="ts">
  import KeyRound from '@lucide/svelte/icons/key-round';
  import Pencil from '@lucide/svelte/icons/pencil';
  import { untrack } from 'svelte';
  import { invalidateAll } from '$app/navigation';
  import {
    closeSessions,
    deleteUser,
    renewInvitation,
    resetOtp,
    setRoles,
    updateUser,
    type Account,
    type Invitation,
    type Show
  } from '#lib/api.ts';
  import ConfirmButton from '#lib/components/ConfirmButton.svelte';
  import RoleEditor from '#lib/components/RoleEditor.svelte';
  import type { Grant } from '#lib/grants.ts';
  import { t } from '#lib/i18n/index.ts';
  import type { Actions } from '#lib/sensitive.svelte.ts';

  interface Props {
    account: Account;
    shows: Show[];
    actions: Actions;
    /** Son propre compte : un autre admin doit réinitialiser sa double authentification. */
    self: boolean;
    oninvitation: (invitation: Invitation) => void;
  }

  let { account, shows, actions, self, oninvitation }: Props = $props();

  let open = $state(false);
  let name = $state('');
  let isActive = $state(true);
  let grants = $state.raw<Grant[]>(untrack(() => account.roles));

  function toggle() {
    open = !open;
    ({ name, isActive, roles: grants } = account);
  }

  const change = (action: () => Promise<void>, done: 'saved' | 'sessions_closed' | 'otp_reset') =>
    actions.run(
      async () => {
        await action();
        await invalidateAll();
      },
      t(`accounts.${done}`)
    );

  const remove = () =>
    actions.run(async () => {
      await deleteUser(account.id);
      await invalidateAll();
    }, t('accounts.deleted'));

  const link = () =>
    actions.run(async () => {
      oninvitation(await renewInvitation(account.id));
      await invalidateAll();
    });

  const names = $derived([...new Set(account.roles.map((grant) => grant.role))]);
</script>

<article class="card">
  <div class="row head">
    <span class="avatar-letter" aria-hidden="true">{account.name.slice(0, 1).toUpperCase()}</span>
    <div class="who">
      <strong>{account.name}</strong>
      <span class="muted">{account.email}</span>
    </div>
    <div class="row">
      {#each names as role (role)}
        <span class="badge">{t(`roles.${role}`)}</span>
      {:else}
        <span class="badge wait">{t('accounts.no_role')}</span>
      {/each}
      {#if account.otpActive}
        <span class="badge ok">
          <KeyRound size={14} strokeWidth={1.5} aria-hidden="true" />
          {t('accounts.otp_on')}
        </span>
      {/if}
      {#if !account.hasPassword}
        <span class="badge wait">{t('accounts.pending')}</span>
      {/if}
      {#if !account.isActive}
        <span class="badge">✕ {t('accounts.disabled')}</span>
      {/if}
    </div>
    <button type="button" class="ghost edit" aria-expanded={open} onclick={toggle}>
      <Pencil size={16} strokeWidth={1.5} aria-hidden="true" />
      {t(open ? 'common.close' : 'common.edit')}
    </button>
  </div>

  {#if open}
    <form
      class="row"
      onsubmit={(event) => {
        event.preventDefault();
        void change(() => updateUser(account.id, name, isActive), 'saved');
      }}
    >
      <label>{t('accounts.name')} <input required maxlength="200" bind:value={name} /></label>
      <label class="check">
        <input type="checkbox" bind:checked={isActive} />
        {t('accounts.active')}
      </label>
      <button disabled={actions.busy}>{t('common.save')}</button>
    </form>

    <RoleEditor {grants} {shows} onchange={(next) => (grants = next)} />
    <p>
      <button
        type="button"
        disabled={actions.busy}
        onclick={() => change(() => setRoles(account.id, grants), 'saved')}
      >
        {t('accounts.roles_save')}
      </button>
    </p>

    <div class="row">
      {#if account.isActive}
        <button type="button" class="ghost" disabled={actions.busy} onclick={link}>
          {t('accounts.new_link')}
        </button>
      {/if}
      <button
        type="button"
        class="ghost"
        disabled={actions.busy}
        onclick={() => change(() => closeSessions(account.id), 'sessions_closed')}
      >
        {t('accounts.close_sessions')}
      </button>
      {#if account.otpActive && !self}
        <ConfirmButton
          label={t('accounts.reset_otp')}
          warning={t('accounts.reset_otp_confirm')}
          disabled={actions.busy}
          onconfirm={() => change(() => resetOtp(account.id), 'otp_reset')}
        />
      {/if}
      <ConfirmButton
        label={t('accounts.delete')}
        warning={t('accounts.delete_confirm')}
        disabled={actions.busy}
        onconfirm={remove}
      />
    </div>
  {/if}
</article>

<style>
  .head {
    gap: var(--space);
  }

  .who {
    display: flex;
    flex-direction: column;
    min-width: 0;
    overflow-wrap: anywhere;
  }

  .edit {
    margin-inline-start: auto;
  }

  form {
    margin-block: var(--space);
    align-items: flex-end;
  }
</style>
