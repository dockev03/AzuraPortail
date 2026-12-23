import type { Role, Session } from '#lib/api.ts';

export type Grant = Session['roles'][number];

export const roles: Role[] = [
  'contributor',
  'editor',
  'host',
  'music_programmer',
  'station_manager',
  'sales',
  'admin'
];

/** Le rôle admin vaut toujours pour toute la station. */
export const canBeLimited = (role: Role) => role !== 'admin';

export const hasGrant = (grants: Grant[], role: Role, showId: string | null) =>
  grants.some((grant) => grant.role === role && grant.showId === showId);

/** Toute la station et une liste d'émissions s'excluent pour un même rôle. */
export function toggleGrant(grants: Grant[], role: Role, showId: string | null): Grant[] {
  if (hasGrant(grants, role, showId)) {
    return grants.filter((grant) => grant.role !== role || grant.showId !== showId);
  }
  const kept = grants.filter(
    (grant) => grant.role !== role || (showId !== null && grant.showId !== null)
  );
  return [...kept, { role, showId }];
}
