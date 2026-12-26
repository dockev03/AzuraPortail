import { describe, expect, it } from 'vitest';
import {
  difference,
  emptyFormat,
  fieldsFor,
  figure,
  logQuery,
  move,
  regroup,
  shortDuration
} from './statistics.ts';

describe('audience', () => {
  it('montre la valeur réelle, jamais zéro pour une valeur inconnue', () => {
    expect(figure(2.5, '?')).toBe('2,5');
    expect(figure(null, '?')).toBe('?');
  });

  it('donne le pourcentage en complément, et seulement sur une base suffisante', () => {
    expect(difference(1, 2)).toBe('+1');
    expect(difference(-5, 20)).toBe('-5 (-25 %)');
    expect(difference(null, 20)).toBeNull();
  });
});

describe('formats de relevé', () => {
  it('retire les colonnes sans objet quand on cumule par titre', () => {
    const layout = emptyFormat().layout;
    layout.columns = [
      { field: 'start_time', header: 'Heure' },
      { field: 'title', header: 'Titre' }
    ];

    expect(regroup(layout, 'title').columns.map((c) => c.field)).toEqual(['title']);
    expect(fieldsFor('play')).not.toContain('count');
  });

  it('déplace une colonne sans sortir de la liste', () => {
    expect(move([1, 2, 3], 2, -1)).toEqual([1, 3, 2]);
    expect(move([1, 2, 3], 0, -1)).toEqual([1, 2, 3]);
  });

  it('écrit les filtres et les durées', () => {
    expect(logQuery({ from: '2026-06-01', to: '', dressing: true })).toBe(
      'from=2026-06-01&dressing=true'
    );
    expect(shortDuration('00:03:25.4000000')).toBe('00:03:25');
  });
});
