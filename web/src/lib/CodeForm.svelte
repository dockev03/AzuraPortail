<script lang="ts">
  import type { Snippet } from 'svelte';
  import Notice from '#lib/components/Notice.svelte';
  import { ApiError } from '#lib/api.ts';
  import { errorMessage, t } from '#lib/i18n/index.ts';

  interface Props {
    label: string;
    onsubmit: (code: string) => Promise<void>;
    oncancel: () => void;
    children?: Snippet;
  }

  let { label, onsubmit, oncancel, children }: Props = $props();
  let code = $state('');
  let error = $state('');
  let busy = $state(false);

  async function submit() {
    busy = true;
    error = '';
    try {
      await onsubmit(code);
    } catch (cause) {
      error = cause instanceof ApiError ? cause.message : errorMessage(undefined);
    } finally {
      code = '';
      busy = false;
    }
  }
</script>

<form
  onsubmit={(event) => {
    event.preventDefault();
    void submit();
  }}
>
  <p>{label}</p>
  <p>
    <label for="otp-code">{t('otp.code')}</label>
    <input
      id="otp-code"
      type="text"
      autocomplete="one-time-code"
      autocapitalize="off"
      spellcheck="false"
      maxlength="64"
      aria-describedby="otp-hint"
      required
      bind:value={code}
    />
  </p>
  <p id="otp-hint">{t('otp.code_hint')}</p>
  {@render children?.()}
  {#if error}
    <Notice kind="error">{error}</Notice>
  {/if}
  <button disabled={busy}>{t('otp.submit')}</button>
  <button type="button" class="ghost" onclick={oncancel}>{t('security.cancel')}</button>
</form>
