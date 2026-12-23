<script lang="ts">
  import { goto } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { ApiError, logout } from '#lib/api.ts';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import { page } from '$app/state';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  let error = $state('');

  const roles = $derived([...new Set(data.session.roles.map((grant) => grant.role))]);

  async function leave() {
    try {
      await logout();
    } catch (cause) {
      // Session déjà fermée : le résultat voulu est atteint.
      if (!(cause instanceof ApiError && cause.status === 401)) {
        error = cause instanceof ApiError ? cause.message : errorMessage(undefined);
        return;
      }
    }
    await goto(resolve('/login'));
  }
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name)}</title>
</svelte:head>

<main>
  <h1>{t('home.heading').replace('{name}', () => data.session.name)}</h1>

  {#if data.session.otpSetupRequired}
    <p role="status">{t('home.otp_required')}</p>
    <p><a href={resolve('/security')}>{t('home.otp_activate')}</a></p>
  {/if}

  {#if !data.session.otpSetupRequired}
    <nav>
      <a href={resolve('/notifications')}>{t('home.notifications')}</a>
      <a href={resolve('/security')}>{t('home.security')}</a>
      {#if roles.includes('admin')}
        <a href={resolve('/audit')}>{t('home.audit')}</a>
        <a href={resolve('/settings/station')}>{t('home.settings')}</a>
        <a href={resolve('/devices')}>{t('home.devices')}</a>
      {/if}
    </nav>
  {/if}

  {#if roles.length === 0}
    <p>{t('home.no_role')}</p>
  {:else}
    <h2>{t('home.roles')}</h2>
    <ul>
      {#each roles as role (role)}
        <li>{t(`roles.${role}`)}</li>
      {/each}
    </ul>
  {/if}

  {#if error}
    <p role="alert">{error}</p>
  {/if}
  <button type="button" onclick={leave}>{t('home.logout')}</button>
</main>
