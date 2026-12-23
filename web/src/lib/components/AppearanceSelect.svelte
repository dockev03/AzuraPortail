<script lang="ts">
  import { chooseAppearance, choices, currentAppearance, type Choice } from '#lib/appearance.ts';
  import { t } from '#lib/i18n/index.ts';

  let appearance = $state<Choice>(currentAppearance());

  // Deux exemplaires (rail et « Plus ») : chacun relit le choix quand on l'atteint.
  const refresh = () => (appearance = currentAppearance());
</script>

<label>
  {t('appearance.label')}
  <select bind:value={appearance} onfocus={refresh} onchange={() => chooseAppearance(appearance)}>
    <option value="">{t('appearance.station')}</option>
    {#each choices as choice (choice)}
      <option value={choice}>{t(`appearance.${choice}`)}</option>
    {/each}
  </select>
</label>
