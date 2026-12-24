import { describe, expect, it } from 'vitest';
import { day, isValidSheet, isValidWindow, newWindow, sheetOf } from './campaigns.ts';

describe('saisie d’une campagne', () => {
  const window = newWindow();

  it('une tranche tient dans la journée, minuit compris', () => {
    expect(isValidWindow(window)).toBe(true);
    expect(isValidWindow({ ...window, start: '18:00', end: '00:00' })).toBe(true);
    expect(isValidWindow({ ...window, start: '09:00', end: '07:00' })).toBe(false);
    expect(isValidWindow({ ...window, days: [] })).toBe(false);
  });

  it('la fiche demande un annonceur, une période dans l’ordre et une tranche', () => {
    const sheet = {
      ...sheetOf(undefined, 'a'),
      name: 'Été',
      startDate: '2027-06-01',
      endDate: '2027-06-30'
    };
    expect(isValidSheet(sheet)).toBe(true);
    expect(isValidSheet({ ...sheet, endDate: '2027-05-31' })).toBe(false);
    expect(isValidSheet({ ...sheet, windows: [] })).toBe(false);
    expect(isValidSheet({ ...sheet, advertiserId: '' })).toBe(false);
  });

  it('la date s’affiche à la française', () => {
    expect(day('2027-03-28')).toBe('28/03/2027');
  });
});
