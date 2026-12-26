<script lang="ts">
  import ArrowDown from '@lucide/svelte/icons/arrow-down';
  import ArrowUp from '@lucide/svelte/icons/arrow-up';
  import X from '@lucide/svelte/icons/x';
  import { untrack } from 'svelte';
  import { maxSlots, moveSlot, type Clock } from '#lib/clocks.ts';
  import { t } from '#lib/i18n/index.ts';
  import type { Category } from '#lib/library.ts';

  interface Props {
    /** Absente : nouvelle heure type. */
    clock?: Clock;
    categories: Category[];
    busy: boolean;
    onsave: (name: string, slots: string[]) => void;
    oncancel: () => void;
  }

  let { clock, categories, busy, onsave, oncancel }: Props = $props();

  let name = $state(untrack(() => clock?.name ?? ''));
  let slots = $state(untrack(() => (clock?.slots ?? ['']).map((id) => id ?? '')));
  const valid = $derived(slots.length > 0 && slots.every(Boolean));
</script>

<form
  class="card"
  onsubmit={(event) => {
    event.preventDefault();
    if (valid) onsave(name, $state.snapshot(slots));
  }}
>
  <h2>{t(clock ? 'clocks.edit' : 'clocks.add')}</h2>
  <label class="name">
    {t('clocks.name')} <input required maxlength="80" bind:value={name} />
  </label>
  <p class="muted">{t('clocks.slots_help')}</p>
  <ol>
    {#each slots.keys() as index (index)}
      <li>
        <div class="row">
          <select
            required
            aria-label={t('clocks.slot').replace('{n}', () => String(index + 1))}
            bind:value={slots[index]}
          >
            <option value="">{t('clocks.choose_category')}</option>
            {#each categories as category (category.id)}
              <option value={category.id}>{category.name} ({category.tracks})</option>
            {/each}
          </select>
          <button
            type="button"
            class="ghost"
            aria-label={t('clocks.up')}
            disabled={index === 0}
            onclick={() => (slots = moveSlot(slots, index, -1))}
          >
            <ArrowUp size={18} strokeWidth={1.5} aria-hidden="true" />
          </button>
          <button
            type="button"
            class="ghost"
            aria-label={t('clocks.down')}
            disabled={index === slots.length - 1}
            onclick={() => (slots = moveSlot(slots, index, 1))}
          >
            <ArrowDown size={18} strokeWidth={1.5} aria-hidden="true" />
          </button>
          <button
            type="button"
            class="ghost"
            aria-label={t('clocks.remove_slot')}
            onclick={() => (slots = slots.filter((_, i) => i !== index))}
          >
            <X size={18} strokeWidth={1.5} aria-hidden="true" />
          </button>
        </div>
      </li>
    {/each}
  </ol>
  <div class="row">
    <button
      type="button"
      class="ghost"
      disabled={slots.length >= maxSlots}
      onclick={() => (slots = [...slots, slots.at(-1) ?? ''])}
    >
      {t('clocks.add_slot')}
    </button>
    <button disabled={busy || !valid}>{t('common.save')}</button>
    <button type="button" class="ghost" onclick={oncancel}>{t('common.cancel')}</button>
  </div>
</form>

<style>
  .name {
    max-width: 24rem;
  }

  li {
    margin-bottom: 0.5rem;
  }

  select {
    max-width: 20rem;
  }
</style>
