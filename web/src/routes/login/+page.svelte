<script lang="ts">
  import { goto } from '$app/navigation';
  import { resolve } from '$app/paths';
  import CodeForm from '#lib/CodeForm.svelte';
  import { ApiError, currentSession, login, logout, sendCode } from '#lib/api.ts';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import { page } from '$app/state';
  import { pageTitle } from '#lib/title.ts';

  let { data } = $props();
  // Page rechargée entre le mot de passe et le code : on reprend au code.
  let codeExpected = $derived(data.codeExpected);
  let trust = $state(false);
  let email = $state('');
  let password = $state('');
  let error = $state('');
  let busy = $state(false);

  async function submit() {
    busy = true;
    error = '';
    try {
      await login(email, password);
      if ((await currentSession())?.otpPending) codeExpected = true;
      else await goto(resolve('/'));
      password = '';
    } catch (cause) {
      password = '';
      error = cause instanceof ApiError ? cause.message : errorMessage(undefined);
    } finally {
      busy = false;
    }
  }

  async function verify(code: string) {
    await sendCode(code, trust);
    await goto(resolve('/'));
  }

  async function restart() {
    // Session en attente déjà expirée : le résultat voulu est atteint.
    await logout().catch(() => undefined);
    codeExpected = false;
    error = '';
  }
</script>

<svelte:head>
  <title>{pageTitle(page.data.branding.name, t('login.heading'))}</title>
</svelte:head>

<main>
  <h1>{t('login.heading')}</h1>
  {#if codeExpected}
    <CodeForm label={t('otp.prompt')} onsubmit={verify} oncancel={restart}>
      <p>
        <label><input type="checkbox" bind:checked={trust} /> {t('otp.trust')}</label>
      </p>
    </CodeForm>
    <p>{t('otp.lost')}</p>
  {:else}
    <form
      onsubmit={(event) => {
        event.preventDefault();
        void submit();
      }}
    >
      <p>
        <label for="email">{t('common.email')}</label>
        <input id="email" type="email" autocomplete="username" required bind:value={email} />
      </p>
      <p>
        <label for="password">{t('common.password')}</label>
        <input
          id="password"
          type="password"
          autocomplete="current-password"
          required
          bind:value={password}
        />
      </p>
      {#if error}
        <p role="alert">{error}</p>
      {/if}
      <button disabled={busy}>{t('login.submit')}</button>
    </form>
    <p>{t('login.forgotten')}</p>
  {/if}
</main>
