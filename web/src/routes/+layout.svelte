<script lang="ts">
  import '../app.css';
  import { resolve } from '$app/paths';
  import { chooseAppearance, choices, currentAppearance, type Choice } from '#lib/appearance.ts';
  import { t } from '#lib/i18n/index.ts';

  let { data, children } = $props();
  let appearance = $state<Choice>(currentAppearance());
</script>

<svelte:head>
  {#if data.branding.icon}
    <link rel="icon" href={data.branding.icon} />
  {/if}
</svelte:head>

<header>
  <a class="brand" href={resolve('/')}>
    {#if data.branding.logoLight && data.branding.logoDark}
      <img class="logo-light" src={data.branding.logoLight} alt="" />
      <img class="logo-dark" src={data.branding.logoDark} alt="" />
    {:else if data.branding.logoLight || data.branding.logoDark}
      <img src={data.branding.logoLight ?? data.branding.logoDark} alt="" />
    {/if}
    <span>
      <strong>{data.branding.name}</strong>
      {#if data.branding.slogan}
        <small>{data.branding.slogan}</small>
      {/if}
    </span>
  </a>
  <label>
    {t('appearance.label')}
    <select bind:value={appearance} onchange={() => chooseAppearance(appearance)}>
      <option value="">{t('appearance.station')}</option>
      {#each choices as choice (choice)}
        <option value={choice}>{t(`appearance.${choice}`)}</option>
      {/each}
    </select>
  </label>
</header>

{@render children()}
