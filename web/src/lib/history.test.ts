import { describe, expect, it } from 'vitest';
import {
  axisLabel,
  breakdownQuery,
  type Cause,
  countryName,
  type Figures,
  gaps,
  historyQuery,
  isPartial,
  type Line,
  lineLabel,
  measure,
  moveTo,
  percent,
  type Period,
  periodLabel,
  runs,
  startPeriod,
  startScope,
  startSpan,
  ticks
} from './history.ts';

const counts = (listeners: number) => ({ listeners, connections: 7, listenSeconds: 5400 });

/** Un nombre : relevée, zéro compris ; un texte : la cause du trou. */
const figures = (day: number, state: number | Cause, coverage = 1): Figures => {
  const date = `2026-01-${String(day).padStart(2, '0')}`;
  const isHole = typeof state === 'string';
  return {
    startsOn: date,
    endsOn: date,
    cause: isHole ? state : null,
    coverage: isHole ? null : coverage,
    airSeconds: null,
    audience: isHole ? null : counts(state),
    bots: null
  };
};
const list = (...states: (number | Cause)[]) => states.map((s, index) => figures(index + 1, s));
const values = (...states: (number | Cause)[]) =>
  list(...states).map((f) => measure(f.audience, 'listeners'));
const period = (now: Figures, yearBefore: Figures | null = null): Period => ({
  figures: now,
  yearBefore,
  delta: null,
  breakdown: null
});

describe('trous de la courbe', () => {
  it('un trou coupe le tracé, où qu’il soit', () => {
    expect(runs(values('expired', 3, 4, 'purged', 5, 'pending'))).toEqual([[1, 2], [4]]);
    expect(runs(values(1, 2))).toEqual([[0, 1]]);
    expect(runs(values('expired', 'expired'))).toEqual([]);
  });

  it('un zéro relevé reste sur la courbe, un trou n’a pas de valeur', () => {
    expect(values(0, 'unproven')).toEqual([0, null]);
    expect(runs(values(2, 0, 1))).toEqual([[0, 1, 2]]);
    expect(gaps(list(0))).toEqual([]);
  });

  it('réunit les trous voisins de même cause, et eux seulement', () => {
    const found = gaps(list('expired', 'expired', 'purged', 4, 'purged'));

    expect(found.map((gap) => [gap.first, gap.last, gap.cause])).toEqual([
      [0, 1, 'expired'],
      [2, 2, 'purged'],
      [4, 4, 'purged']
    ]);
    expect([found[0]!.startsOn, found[0]!.endsOn]).toEqual(['2026-01-01', '2026-01-02']);
  });
});

describe('comparaison à l’année d’avant', () => {
  it('chaque année a ses propres trous', () => {
    const periods = [
      period(figures(1, 3), figures(1, 'no_record')),
      period(figures(2, 'expired'), figures(2, 5))
    ];

    expect(gaps(periods.map((p) => p.figures)).map((gap) => gap.first)).toEqual([1]);
    expect(gaps(periods.map((p) => p.yearBefore)).map((gap) => gap.first)).toEqual([0]);
    expect(runs(periods.map((p) => measure(p.yearBefore?.audience, 'listeners')))).toEqual([[1]]);
  });

  it('sans comparaison, il n’y a ni valeur ni trou', () => {
    expect(gaps([null, null])).toEqual([]);
    expect(measure(undefined, 'listeners')).toBeNull();
  });
});

describe('périodes', () => {
  it('s’ouvre sur la dernière relevée, zéro compris', () => {
    expect(startPeriod(list(3, 0, 'pending').map((f) => period(f)))).toBe(1);
    expect(startPeriod(list('expired', 'pending').map((f) => period(f)))).toBe(1);
  });

  it('se nomme par jour, semaine ou mois, sans décalage de fuseau', () => {
    const week = { ...figures(1, 1), startsOn: '2025-12-29', endsOn: '2026-01-04' };

    expect(periodLabel('day', figures(1, 1))).toBe('jeudi 1 janvier 2026');
    expect(periodLabel('week', week)).toBe('du 29/12/2025 au 04/01/2026');
    expect(periodLabel('month', figures(1, 1))).toBe('janvier 2026');
    expect(axisLabel('week', week.startsOn)).toBe('29/12/25');
  });

  it('se choisit au clavier sans sortir de la courbe', () => {
    expect(moveTo('ArrowLeft', 0, 5)).toBe(0);
    expect(moveTo('ArrowRight', 4, 5)).toBe(4);
    expect(moveTo('Home', 3, 5)).toBe(0);
    expect(moveTo('End', 3, 5)).toBe(4);
    expect(moveTo('Tab', 3, 5)).toBeNull();
  });
});

describe('chiffres', () => {
  it('la part confirmée n’est jamais arrondie vers le haut', () => {
    expect(percent(0.996)).toBe('99 %');
    expect(percent(0.29)).toBe('29 %');
    expect(percent(1)).toBe('100 %');
    expect(percent(null)).toBeNull();
    expect(isPartial(figures(1, 3, 0.89))).toBe(true);
    expect(isPartial(figures(1, 3, 0.9))).toBe(false);
    expect(isPartial(figures(1, 'expired'))).toBe(false);
  });

  it('l’échelle part de zéro, sans demi-auditeur', () => {
    expect(ticks(2, 'listeners')).toEqual([0, 1, 2]);
    expect(ticks(0, 'listeners')).toEqual([0, 1]);
    expect(ticks(87, 'connections')).toEqual([0, 50, 100]);
    expect(ticks(1.1, 'hours')).toEqual([0, 0.5, 1, 1.5]);
  });

  it('compte les écoutes en heures', () => {
    expect(measure(counts(1), 'hours')).toBe(1.5);
  });
});

describe('portée et adresses', () => {
  const shows = [
    { id: 'a', name: 'A', kind: 'program' },
    { id: 'b', name: 'B', kind: 'segment' }
  ];

  it('sans droit sur la station, s’ouvre sur la première émission', () => {
    expect(startScope({ canSeeStation: false, shows }, '')).toBe('a');
    expect(startScope({ canSeeStation: false, shows }, 'inconnue')).toBe('a');
    expect(startScope({ canSeeStation: false, shows }, 'b')).toBe('b');
    expect(startScope({ canSeeStation: false, shows: [] }, '')).toBeNull();
    expect(startScope({ canSeeStation: true, shows }, '')).toBe('');
  });

  it('propose la semaine pour une émission, le jour pour la station', () => {
    expect(startSpan('', 'a')).toBe('week');
    expect(startSpan('', '')).toBe('day');
    expect(startSpan('month', 'a')).toBe('month');
    expect(startSpan('year', '')).toBe('day');
  });

  it('n’envoie que les filtres remplis', () => {
    const filter = { showId: '', span: 'day', from: '', to: '', compare: false } as const;

    expect(historyQuery(filter)).toBe('span=day');
    expect(historyQuery({ ...filter, showId: 'a', from: '2026-01-01', compare: true })).toBe(
      'showId=a&span=day&from=2026-01-01&compare=true'
    );
  });

  it('la répartition ne porte que sur une période', () => {
    expect(breakdownQuery('', 'month', '2026-01-01', 'city')).toBe(
      'span=month&from=2026-01-01&to=2026-01-01&breakdown=city'
    );
  });
});

describe('répartition', () => {
  const line = (value: string, country: string | null = null, region: string | null = null) =>
    ({ value, country, region, counts: counts(1) }) satisfies Line;

  it('nomme les pays, et dit ce qui est inconnu', () => {
    expect(countryName('FR')).toBe('France');
    expect(countryName('n’importe quoi')).toBe('n’importe quoi');
    expect(lineLabel('country', line('')).name).toBe('Inconnu');
    expect(lineLabel('device', line('desktop')).name).toBe('Ordinateur');
    expect(lineLabel('device', line('fridge')).name).toBe('fridge');
  });

  it('situe une ville, pour distinguer les homonymes', () => {
    expect(lineLabel('city', line('Caen', 'FR', 'Normandy'))).toEqual({
      name: 'Caen',
      detail: 'Normandy, France'
    });
  });
});
