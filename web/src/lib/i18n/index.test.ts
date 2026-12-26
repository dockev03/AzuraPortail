import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { errorMessage, t } from './index';

const apiErrors = readFileSync(
  new URL('../../../../src/AzuraPortail.Api/ApiErrors.cs', import.meta.url),
  'utf8'
);
const montageErrors = readFileSync(
  new URL('../../../../src/AzuraPortail.Infrastructure/Montage/MontageService.cs', import.meta.url),
  'utf8'
);
const planningErrors = readFileSync(
  new URL('../../../../src/AzuraPortail.Core/Planning/Planning.cs', import.meta.url),
  'utf8'
).split('class PlanningErrors')[1];
const libraryErrors = readFileSync(
  new URL('../../../../src/AzuraPortail.Infrastructure/Music/LibraryEditor.cs', import.meta.url),
  'utf8'
);
const codes = [
  ...(apiErrors + montageErrors + planningErrors + libraryErrors).matchAll(
    /const string (?!CodeKey|Entity)\w+ = "(\w+)"/g
  )
].map((m) => m[1]);

describe('traductions', () => {
  it('couvre chaque code d’erreur de l’API', () => {
    expect(codes.length).toBeGreaterThan(0);
    for (const code of codes) {
      if (code !== 'unexpected_error') {
        expect(errorMessage(code)).not.toBe(t('errors.unexpected_error'));
      }
    }
  });

  it('retombe sur le message générique pour un code inconnu', () => {
    expect(errorMessage('inconnu')).toBe(t('errors.unexpected_error'));
  });
});
