import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { errorMessage, t } from './index';

const apiErrors = readFileSync(
  new URL('../../../../src/AzuraPortail.Api/ApiErrors.cs', import.meta.url),
  'utf8'
);
const codes = [...apiErrors.matchAll(/const string (?!CodeKey)\w+ = "(\w+)"/g)].map((m) => m[1]);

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
