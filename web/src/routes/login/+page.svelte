<script lang="ts">
  import { goto } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { ApiError, login } from '#lib/api.ts';
  import { errorMessage, t } from '#lib/i18n/index.ts';

  let email = $state('');
  let password = $state('');
  let error = $state('');
  let busy = $state(false);

  async function submit() {
    busy = true;
    error = '';
    try {
      await login(email, password);
      await goto(resolve('/'));
    } catch (cause) {
      password = '';
      error = cause instanceof ApiError ? cause.message : errorMessage(undefined);
    } finally {
      busy = false;
    }
  }
</script>

<svelte:head>
  <title>{t('login.heading')} · {t('app.title')}</title>
</svelte:head>

<main>
  <h1>{t('login.heading')}</h1>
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
</main>
