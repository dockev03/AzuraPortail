<script lang="ts">
  import type { Show } from '#lib/api.ts';
  import { canBeLimited, hasGrant, roles, toggleGrant, type Grant } from '#lib/grants.ts';
  import { t } from '#lib/i18n/index.ts';

  interface Props {
    grants: Grant[];
    shows: Show[];
    onchange: (grants: Grant[]) => void;
  }

  let { grants, shows, onchange }: Props = $props();
</script>

<fieldset class="roles">
  <legend>{t('accounts.roles')}</legend>
  {#each roles as role (role)}
    <div class="role">
      <strong>{t(`roles.${role}`)}</strong>
      <label class="check">
        <input
          type="checkbox"
          checked={hasGrant(grants, role, null)}
          onchange={() => onchange(toggleGrant(grants, role, null))}
        />
        {t('accounts.whole_station')}
      </label>
      {#if canBeLimited(role) && shows.length > 0}
        <details>
          <summary>
            {t('accounts.shows').replace('{count}', () =>
              String(grants.filter((grant) => grant.role === role && grant.showId).length)
            )}
          </summary>
          {#each shows as show (show.id)}
            <label class="check">
              <input
                type="checkbox"
                checked={hasGrant(grants, role, show.id)}
                onchange={() => onchange(toggleGrant(grants, role, show.id))}
              />
              {show.name}
            </label>
          {/each}
        </details>
      {/if}
    </div>
  {/each}
</fieldset>

<style>
  fieldset {
    margin: 0;
    padding: 0;
    border: none;
  }

  .role {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(12rem, 1fr));
    align-items: start;
    gap: 0.25rem var(--space);
    padding-block: 0.4rem;
    border-bottom: 1px solid var(--surface-2);
  }
</style>
