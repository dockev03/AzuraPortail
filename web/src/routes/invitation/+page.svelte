<script lang="ts">
  import { resolve } from '$app/paths';
  import { ApiError, acceptInvitation } from '#lib/api.ts';
  import Notice from '#lib/components/Notice.svelte';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import { page } from '$app/state';
  import { pageTitle } from '#lib/title.ts';

  // Le jeton suit « # » : le navigateur ne l'envoie jamais au serveur avec l'adresse.
  const token = page.url.hash.slice(1);

  let password = $state('');
  let confirmation = $state('');
  let error = $state('');
  let busy = $state(false);
  let done = $state(false);

  async function submit() {
    if (password !== confirmation) {
      error = t('invitation.mismatch');
      return;
    }
    busy = true;
    error = '';
    try {
      await acceptInvitation(token, password);
      done = true;
    } catch (cause) {
      error = cause instanceof ApiError ? cause.message : errorMessage(undefined);
    } finally {
      busy = false;
    }
  }
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('invitation.heading'))}</title>
</svelte:head>

<main class="narrow">
  <h1>{t('invitation.heading')}</h1>
  <div class="card">
    {#if done}
      <p role="status">{t('invitation.done')}</p>
      <p><a href={resolve('/login')}>{t('login.submit')}</a></p>
    {:else if !token}
      <Notice kind="error">{t('invitation.missing')}</Notice>
    {:else}
      <form
        onsubmit={(event) => {
          event.preventDefault();
          void submit();
        }}
      >
        <p id="rules">{t('invitation.rules')}</p>
        <p>
          <label for="password">{t('common.password')}</label>
          <input
            id="password"
            type="password"
            autocomplete="new-password"
            aria-describedby="rules"
            minlength="12"
            maxlength="200"
            required
            bind:value={password}
          />
        </p>
        <p>
          <label for="confirmation">{t('invitation.confirm')}</label>
          <input
            id="confirmation"
            type="password"
            autocomplete="new-password"
            required
            bind:value={confirmation}
          />
        </p>
        {#if error}
          <Notice kind="error">{error}</Notice>
        {/if}
        <button disabled={busy}>{t('invitation.submit')}</button>
      </form>
    {/if}
  </div>
</main>
