import { describe, expect, it } from 'vitest';
import { changesOf, emptyBulk, filtersFrom, languageName, none, query } from './library.ts';

describe('bibliothèque', () => {
  it('garde les filtres dans l’adresse, sans les valeurs par défaut', () => {
    const filters = filtersFrom(new URLSearchParams('q=été&status=duplicates&page=3'));
    expect(filters).toMatchObject({ q: 'été', status: 'duplicates', page: 3, language: '' });
    expect(filtersFrom(new URLSearchParams(query(filters)))).toEqual(filters);
    expect(query(filtersFrom(new URLSearchParams('status=autre&page=-2')))).toBe('');
  });

  it('n’envoie en masse que les champs remplis', () => {
    expect(changesOf(emptyBulk())).toEqual({});
    expect(
      changesOf({
        ...emptyBulk(),
        genre: ' Pop ',
        language: 'unknown',
        category: none,
        energy: 0,
        addTags: 'hit, , été'
      })
    ).toEqual({
      genre: 'Pop',
      language: '',
      categoryId: none,
      energy: 0,
      addTags: ['hit', 'été']
    });
  });

  it('nomme les langues connues et garde le code des autres', () => {
    expect(languageName('fr')).toBe('Français');
    expect(languageName('pl')).toBe('pl');
  });
});
