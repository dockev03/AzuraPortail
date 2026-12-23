import { describe, expect, it } from 'vitest';
import { toggleGrant, type Grant } from './grants.ts';

describe('rôles d’un compte', () => {
  const show: Grant = { role: 'host', showId: 'a' };
  const other: Grant = { role: 'host', showId: 'b' };
  const station: Grant = { role: 'host', showId: null };
  const sales: Grant = { role: 'sales', showId: null };

  it('cumule des émissions et retire celle qu’on décoche', () => {
    expect(toggleGrant([show], 'host', 'b')).toEqual([show, other]);
    expect(toggleGrant([show, other], 'host', 'a')).toEqual([other]);
  });

  it('toute la station remplace les émissions, et inversement, sans toucher aux autres rôles', () => {
    expect(toggleGrant([show, other, sales], 'host', null)).toEqual([sales, station]);
    expect(toggleGrant([station, sales], 'host', 'a')).toEqual([sales, show]);
  });
});
