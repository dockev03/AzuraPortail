import { describe, expect, it } from 'vitest';
import { isValidScreen, screenOf } from './adbreaks.ts';

describe('écran type', () => {
  const sheet = { ...screenOf(undefined, 'jingle'), name: 'Matin' };

  it('demande un nom, des jours et les deux jingles', () => {
    expect(isValidScreen(sheet)).toBe(true);
    expect(isValidScreen({ ...sheet, name: ' ' })).toBe(false);
    expect(isValidScreen({ ...sheet, days: [] })).toBe(false);
    expect(isValidScreen({ ...sheet, closingJingleId: '' })).toBe(false);
  });

  it('exige une fenêtre pour une heure stricte', () => {
    expect(isValidScreen({ ...sheet, mode: 'strict', toleranceMinutes: 0 })).toBe(false);
    expect(isValidScreen({ ...sheet, mode: 'soft', toleranceMinutes: 0 })).toBe(true);
  });
});
