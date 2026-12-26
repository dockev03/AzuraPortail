import { describe, expect, it } from 'vitest';
import { level, takeType } from './recorder';

describe('enregistrement au micro', () => {
  it('prend le premier format que le navigateur sait écrire', () => {
    expect(takeType(() => true)).toBe('audio/webm;codecs=opus');
    expect(takeType((type) => type === 'audio/mp4')).toBe('audio/mp4');
    expect(takeType(() => false)).toBeUndefined();
  });

  it('place le niveau sur 60 dB', () => {
    expect(level(new Float32Array([0, 0]))).toBe(0);
    expect(level(new Float32Array([0.1, -1]))).toBe(1);
    expect(level(new Float32Array([0.0316227766]))).toBeCloseTo(0.5);
    expect(level(new Float32Array([0.00001]))).toBe(0);
  });
});
