import { describe, expect, it } from 'vitest';
import { cutMp3 } from './mp3.ts';

/** MPEG 1 Layer III, 128 kbit/s, 44,1 kHz : 417 octets, 418 avec bourrage. Le corps porte le rang. */
const frame = (index: number, padding = 0) => {
  const bytes = new Uint8Array(417 + padding).fill(index);
  bytes.set([0xff, 0xfb, 0x90 | (padding << 1), 0]);
  return bytes;
};
const join = (...parts: Uint8Array[]) => {
  const all = new Uint8Array(parts.reduce((sum, part) => sum + part.length, 0));
  let at = 0;
  for (const part of parts) {
    all.set(part, at);
    at += part.length;
  }
  return all;
};
const frames = Array.from({ length: 200 }, (_, index) => frame(index, index % 2));
const info = frame(0);
info.set(
  [...'Info'].map((letter) => letter.charCodeAt(0)),
  36
);
const id3 = new Uint8Array(10 + 300);
id3.set([0x49, 0x44, 0x33, 4, 0, 0, 0, 0, 2, 44]);

describe('découpe d’une pré-écoute', () => {
  it('compte les trames, étiquettes à part', () => {
    // 2 s = 88 200 échantillons, 89 305 avec le retard : trame 77, moins trois de mise en route.
    const part = cutMp3(join(id3, info, ...frames), 2000, 3000)!;
    expect(part.bytes[10]).toBe(74);
    expect(part.offset).toBeCloseTo((89_305 - 74 * 1152) / 44_100, 6);
    expect(part.bytes.at(-1)).toBe(116); // 3 s : fin dans la trame 115, une de plus.
    expect(cutMp3(join(...frames), 2000, 3000)!.bytes).toEqual(part.bytes);
  });

  it('depuis le début, et jusqu’au bout du fichier', () => {
    const part = cutMp3(join(...frames), 0, 60_000)!;
    expect(part.bytes).toEqual(join(...frames));
    expect(part.offset).toBeCloseTo(1105 / 44_100, 6);
  });

  it('refuse un autre format et un extrait hors du son', () => {
    expect(cutMp3(new Uint8Array(1000), 0, 1000)).toBeNull();
    expect(cutMp3(join(...frames), 60_000, 61_000)).toBeNull();
  });
});
