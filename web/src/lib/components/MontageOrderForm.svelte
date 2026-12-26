<script lang="ts">
  import { untrack } from 'svelte';
  import { montageEditors, type MontageEditor, type MontageOrder } from '#lib/api.ts';
  import { t } from '#lib/i18n/index.ts';

  interface Props {
    showId: string;
    initial?: MontageOrder;
    disabled: boolean;
    onsave: (order: MontageOrder) => void;
    onclose: () => void;
  }

  let { showId, initial, disabled, onsave, onclose }: Props = $props();

  let editorId = $state(untrack(() => initial?.editorId ?? ''));
  let instructions = $state(untrack(() => initial?.instructions ?? ''));
  let date = $state(untrack(() => initial?.date ?? ''));
  let time = $state(untrack(() => initial?.time.slice(0, 5) ?? '18:00'));
  let editors = $state.raw<MontageEditor[]>([]);

  $effect(() => {
    void montageEditors(showId).then((found) => (editors = found));
  });

  function submit(event: SubmitEvent) {
    event.preventDefault();
    onsave({ editorId: editorId || null, instructions, date, time: `${time}:00` });
  }
</script>

<form class="order" onsubmit={submit}>
  <label>
    {t('montage.editor')}
    <!-- La liste arrive après l'affichage : la valeur est reposée quand elle est là. -->
    {#key editors}
      <select bind:value={editorId}>
        <option value="">{t('montage.open_to_all')}</option>
        {#each editors as editor (editor.id)}
          <option value={editor.id}>{editor.name}</option>
        {/each}
      </select>
    {/key}
  </label>
  <label>
    {t('montage.instructions')}
    <textarea required maxlength="2000" rows="3" bind:value={instructions}></textarea>
  </label>
  <div class="row">
    <label>
      {t('montage.date')}
      <input type="date" required bind:value={date} />
    </label>
    <label>
      {t('montage.time')}
      <input type="time" required bind:value={time} />
    </label>
  </div>
  <div class="row">
    <button type="submit" {disabled}>{t('montage.save')}</button>
    <button type="button" class="ghost" onclick={onclose}>{t('montage.close')}</button>
  </div>
</form>

<style>
  .order {
    display: grid;
    flex: 1 1 100%;
    gap: 0.75rem;
  }
</style>
