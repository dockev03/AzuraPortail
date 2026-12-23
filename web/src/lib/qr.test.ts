import { describe, expect, it } from 'vitest';
import { qrPath } from './qr';

describe('qrPath', () => {
  it('dessine un code entouré de sa marge', () => {
    const { size, path } = qrPath(`otpauth://totp/Radio:a%40example.test?secret=${'A'.repeat(32)}`);

    // 17 + 4 modules par version, plus 4 de marge de chaque côté.
    expect((size - 8 - 17) % 4).toBe(0);
    expect(path.startsWith('M4 4h1v1h-1z')).toBe(true);
  });

  it('accepte un nom de station long', () => {
    expect(() => qrPath(`otpauth://totp/${'%C3%A9'.repeat(200)}`)).not.toThrow();
  });
});
