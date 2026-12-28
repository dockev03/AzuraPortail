<script lang="ts">
  import { untrack } from 'svelte';
  import { t } from '#lib/i18n/index.ts';
  import type { Identity } from '#lib/station.ts';

  interface Props {
    initial: Identity;
    busy: boolean;
    onsave: (identity: Identity) => void;
  }

  let { initial, busy, onsave }: Props = $props();

  // Saisie en cours, indépendante des données tant qu'elle n'est pas enregistrée.
  let identity = $state(untrack(() => ({ ...initial })));
  const timeZones = Intl.supportedValuesOf('timeZone');
</script>

<form
  class="grid"
  onsubmit={(event) => {
    event.preventDefault();
    onsave($state.snapshot(identity));
  }}
>
  <label>
    {t('station.name')} <input required maxlength="200" bind:value={identity.name} />
  </label>
  <label>{t('station.slogan')} <input maxlength="300" bind:value={identity.slogan} /></label>
  <label>
    {t('station.time_zone')}
    <input required list="time-zones" bind:value={identity.timeZone} />
  </label>
  <datalist id="time-zones">
    {#each timeZones as zone (zone)}
      <option value={zone}></option>
    {/each}
  </datalist>
  <label>
    {t('station.language')}
    <select bind:value={identity.language}>
      <option value="fr">{t('station.language.fr')}</option>
    </select>
  </label>
  <p><button disabled={busy}>{t('station.save')}</button></p>
</form>
