<script lang="ts">
  import type { Change, SchedulePreview } from '#lib/api.ts';
  import Notice from '#lib/components/Notice.svelte';
  import { t } from '#lib/i18n/index.ts';
  import { period, replacementText } from '#lib/planning.ts';
  import {
    blockName,
    describeException,
    describeIssue,
    describeSlot,
    isBlocking,
    shortDate,
    whenText
  } from '#lib/schedule.ts';

  interface Props {
    preview: SchedulePreview;
    busy: boolean;
    onpublish: (confirmGaps: boolean) => void;
    oncancel: () => void;
  }

  let { preview, busy, onpublish, oncancel }: Props = $props();
  let confirmed = $state(false);

  const names = $derived(preview.shows);
  const issues = $derived(preview.draft.issues);
  const blocking = $derived(issues.filter(isBlocking));
  const others = $derived(issues.filter((issue) => !isBlocking(issue)));
  const hasGaps = $derived(issues.some((issue) => issue.type === 'gap'));

  function changeText<T>(change: Change<T>, describe: (item: T) => string): string {
    if (!change.before || !change.after) return describe((change.after ?? change.before)!);
    return t('schedule.change_to')
      .replace('{before}', () => describe(change.before!))
      .replace('{after}', () => describe(change.after!));
  }

  const changeKind = (change: Change<unknown>) =>
    t(
      !change.before
        ? 'schedule.change_added'
        : !change.after
          ? 'schedule.change_removed'
          : 'schedule.change_changed'
    );

  // Les créneaux retirés aident à décrire une exception qui les visait.
  const known = $derived([
    ...preview.draft.slots,
    ...preview.slots.flatMap((change) => (change.after ? [] : [change.before!]))
  ]);
  const changes = $derived([
    ...preview.slots.map((c) => ({
      kind: changeKind(c),
      text: changeText(c, (slot) => describeSlot(slot, names))
    })),
    ...preview.exceptions.map((c) => ({
      kind: changeKind(c),
      text: changeText(c, (e) => `${shortDate(e.date)}, ${describeException(e, known, names)}`)
    }))
  ]);

  const spot = (value: SchedulePreview['impacts'][number]['before']) =>
    value ? blockName(value, names) : t('schedule.hole');
</script>

<section class="card">
  <h2>{t('schedule.preview')}</h2>

  <h3>{t('schedule.changes')}</h3>
  <ul>
    {#each changes as change, index (index)}
      <li><span class="badge">{change.kind}</span> {change.text}</li>
    {:else}
      <li>{t('schedule.no_changes')}</li>
    {/each}
  </ul>

  <h3>{t('schedule.impacts')}</h3>
  {#if preview.impacts.length === 0}
    <p class="muted">{t('schedule.impacts_none')}</p>
  {:else}
    <p class="muted">{t('schedule.impacts_hint')}</p>
    <ul>
      {#each preview.impacts as impact, index (index)}
        <li>
          {t('schedule.impact')
            .replace('{name}', () =>
              [impact.title, names[impact.showId]].filter(Boolean).join(' · ')
            )
            .replace('{when}', () => whenText(impact))
            .replace('{before}', () => spot(impact.before))
            .replace('{after}', () => spot(impact.after))}
        </li>
      {/each}
    </ul>
  {/if}

  {#if preview.replacements.length > 0}
    <Notice kind="warning">
      {t('planning.publish_replacements')}
      <ul>
        {#each preview.replacements as replacement (replacement.id)}
          <li>{replacementText(replacement)}</li>
        {/each}
      </ul>
    </Notice>
  {/if}
  {#if preview.bookings.length > 0}
    <Notice kind="warning">
      {t('studio.publish_conflicts')}
      <ul>
        {#each preview.bookings as booking (booking.id)}
          <li>{booking.name} : {period(booking.start, booking.end)}, {booking.reason}</li>
        {/each}
      </ul>
    </Notice>
  {/if}

  {#if blocking.length > 0}
    <Notice kind="error">
      {t('schedule.blocked')}
      <ul>
        {#each blocking as issue, index (index)}
          <li>{describeIssue(issue, preview.draft, names)}</li>
        {/each}
      </ul>
    </Notice>
  {/if}
  {#if others.length > 0}
    <Notice kind="warning">
      <ul>
        {#each others as issue, index (index)}
          <li>{describeIssue(issue, preview.draft, names)}</li>
        {/each}
      </ul>
      {#if hasGaps}
        <label class="check">
          <input type="checkbox" bind:checked={confirmed} />
          {t('schedule.confirm_gaps')}
        </label>
      {/if}
    </Notice>
  {/if}

  <div class="row">
    <button
      type="button"
      disabled={busy || blocking.length > 0 || (hasGaps && !confirmed)}
      onclick={() => onpublish(confirmed)}
    >
      {t('schedule.publish_now')}
    </button>
    <button type="button" class="ghost" onclick={oncancel}>{t('common.cancel')}</button>
  </div>
</section>

<style>
  h3 {
    margin-bottom: 0.25rem;
    font-size: 1rem;
    font-weight: 500;
  }

  ul {
    margin-block: 0.25rem;
    padding-inline-start: 1.25rem;
  }

  li {
    margin-block: 0.25rem;
  }
</style>
