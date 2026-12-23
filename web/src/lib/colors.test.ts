import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';

const root = fileURLToPath(new URL('..', import.meta.url));
const sources = readdirSync(root, { recursive: true, encoding: 'utf8' }).filter(
  (file) => /\.(svelte|css|ts|js|html)$/.test(file) && !file.endsWith('.test.ts')
);

// Seule exception : un QR code doit rester noir sur blanc pour être lu par un téléphone.
const qrCode = /<(?:rect|path)\b[^>]*fill="#(?:fff|000)"/;

// Les couleurs viennent du thème de la station, servi par /api/theme.css (UI.md).
const literal =
  /(?<![\w&/])#(?:[0-9a-f]{8}|[0-9a-f]{6}|[0-9a-f]{3,4})\b|\b(?:rgba?|hsla?|hwb|lab|lch|oklab|oklch)\(/i;
const named =
  /(?:color|background|border|outline|fill|stroke|shadow)[\w-]*\s*:[^;{}]*\b(?:white|black|red|green|blue|orange|yellow|gr[ae]y|silver|purple|pink)\b/i;

describe('couleurs', () => {
  it.each(sources)('%s n’écrit aucune couleur en dur', (file) => {
    const offending = readFileSync(join(root, file), 'utf8')
      .split('\n')
      .filter((line) => (literal.test(line) || named.test(line)) && !qrCode.test(line));

    expect(offending).toEqual([]);
  });

  it('reconnaît les écritures interdites', () => {
    for (const line of ['color: #fff;', 'a { background: rgb(0 0 0) }', 'border: 1px solid red;']) {
      expect(literal.test(line) || named.test(line)).toBe(true);
    }
    for (const line of ['color: var(--text);', "Link('/invitation#' + token)", '&#123;']) {
      expect(literal.test(line) || named.test(line)).toBe(false);
    }
  });
});
