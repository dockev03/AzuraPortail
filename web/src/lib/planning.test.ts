import { describe, expect, it } from 'vitest';
import { hasPlanning, isActive, period } from './planning.ts';
import type { Session } from '#lib/api.ts';

const session = (role: Session['roles'][number]['role']) =>
  ({ roles: [{ role, showId: 's' }], otpSetupRequired: false }) as Session;

describe('planning', () => {
  it('est réservé aux animateurs, responsables et admins', () => {
    expect(hasPlanning(session('host'))).toBe(true);
    expect(hasPlanning(session('contributor'))).toBe(false);
  });

  it('n’écrit la date de fin que si elle diffère', () => {
    expect(period('2026-06-17T07:00:00+02:00', '2026-06-17T09:00:00+02:00')).toBe(
      '17/06/2026 07:00 – 09:00'
    );
    expect(period('2026-06-17T23:00:00+02:00', '2026-06-18T01:00:00+02:00')).toBe(
      '17/06/2026 23:00 – 18/06/2026 01:00'
    );
  });

  it('ne propose plus d’action sur une demande close', () => {
    expect(isActive({ status: 'accepted' })).toBe(true);
    expect(isActive({ status: 'lapsed' })).toBe(false);
    expect(isActive(null)).toBe(false);
  });
});
