<script lang="ts">
  import { ApiError } from '#lib/api.ts';
  import HistoryChart from '#lib/components/HistoryChart.svelte';
  import Notice from '#lib/components/Notice.svelte';
  import {
    fill,
    history,
    historyQuery,
    historyScopes,
    measure,
    percent,
    periodLabel,
    type Period,
    type Scopes,
    startPeriod,
    startScope
  } from '#lib/history.ts';
  import { againstWeekBefore, audienceRange } from '#lib/home.ts';
  import { errorMessage, t } from '#lib/i18n/index.ts';
  import { figure } from '#lib/statistics.ts';

  let { timeZone }: { timeZone: string | null } = $props();

  let scopes = $state<Scopes>();
  /** `undefined` : la portée par défaut ; « » : toute la station. */
  let wanted = $state<string>();
  let periods = $state<Period[]>();
  let failure = $state<string>();
  let selected = $state(0);
  let attempt = $state(0);

  const scope = $derived(scopes ? startScope(scopes, wanted ?? '') : null);
  const empty = $derived(
    periods?.every((period) => !period.figures.audience && !period.yearBefore?.audience) ?? false
  );
  const labels = {
    now: t('home.audience_now'),
    before: t('home.audience_before'),
    gapsBefore: t('home.audience_gaps_before')
  };

  const fail = (error: unknown) =>
    (failure = errorMessage(error instanceof ApiError ? error.code : undefined));

  $effect(() => {
    void attempt;
    historyScopes()
      .then((value) => (scopes = value))
      .catch(fail);
  });

  $effect(() => {
    void attempt;
    if (scope === null) return;
    // Une réponse arrivée après un autre choix est ignorée.
    let current = true;
    periods = undefined;
    failure = undefined;
    const range = audienceRange(new Date(), timeZone);
    history(historyQuery({ showId: scope, span: 'day', compare: false, ...range }))
      .then((value) => {
        if (!current) return;
        periods = againstWeekBefore(value.periods);
        selected = startPeriod(periods);
      })
      .catch((error) => current && fail(error));
    return () => (current = false);
  });

  function retry() {
    failure = undefined;
    attempt++;
  }

  const said = (period: Period) => {
    const value = measure(period.figures.audience, 'listeners');
    return value === null
      ? t(`history.cause_${period.figures.cause ?? 'no_record'}`)
      : fill('history.value', {
          value: figure(value, ''),
          metric: t('history.metric_listeners').toLowerCase(),
          coverage: percent(period.figures.coverage) ?? t('statistics.unknown')
        });
  };
</script>

<section class="card">
  <h2>{t('home.audience')}</h2>
  <p class="muted">{t('home.audience_subtitle')}</p>

  <!-- Un animateur sans droit sur la station choisit parmi ses émissions. -->
  {#if scopes && !scopes.canSeeStation && scopes.shows.length > 1}
    <label>
      {t('home.audience_scope')}
      <select value={scope} onchange={(event) => (wanted = event.currentTarget.value)}>
        {#each scopes.shows as show (show.id)}
          <option value={show.id}>{show.name}</option>
        {/each}
      </select>
    </label>
  {:else if scopes && !scopes.canSeeStation && scopes.shows[0]}
    <p><strong>{scopes.shows[0].name}</strong></p>
  {/if}

  {#if failure}
    <Notice kind="error">{failure}</Notice>
    <button type="button" class="ghost" onclick={retry}>{t('home.card_retry')}</button>
  {:else if scopes && scope === null}
    <p class="empty">{t('history.no_scope')}</p>
  {:else if !periods?.length}
    <p class="muted" role="status">{t('history.loading')}</p>
  {:else}
    {#if empty}<p class="empty">{t('home.audience_none')}</p>{/if}
    <HistoryChart
      {periods}
      {labels}
      span="day"
      metric="listeners"
      {selected}
      onselect={(index) => (selected = index)}
    />
    {#if periods[selected]}
      <!-- Déjà lu par le curseur : montré à qui navigue au clavier sans lecteur d'écran. -->
      <p aria-hidden="true">
        <strong>{periodLabel('day', periods[selected]!.figures)}</strong> : {said(
          periods[selected]!
        )}
      </p>
    {/if}
  {/if}
</section>
