import { describe, expect, it } from 'vitest';
import { fileSize } from './files.ts';

describe('taille d’un fichier', () => {
  it('en ko puis en Mo, à la française', () => {
    expect(fileSize(0)).toBe('0 ko');
    expect(fileSize(10)).toBe('1 ko');
    expect(fileSize(850_000)).toBe('850 ko');
    expect(fileSize(6_450_000)).toBe('6,5 Mo');
  });
});
