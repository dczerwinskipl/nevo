import type { Scope } from '../../../shared/api/scope';
import type { Permission } from '../../roles';
import type { Access } from '../api';
import { type Held, mergeHeld } from '../held';

type Grant = Access['effectiveGrants'][number];

export interface EffectivePermission {
  /** The same permission is there twice when its scopes cannot be added up. */
  key: string;
  id: string;
  scope: Scope;
  sources: Source[];
}

/** What gives the permission: a role, or without `roleId` a permission given to the user directly. */
interface Source {
  key: string;
  roleId?: string;
  scope: Scope;
}

/** What a user can do in each application where they can do something. */
export function effectiveAccess(
  grants: readonly Grant[],
  /** The catalog of permissions, under their applications. */
  catalog: readonly [application: string, Permission[]][],
): [application: string, permissions: EffectivePermission[]][] {
  const effective = mergeHeld(
    grants,
    ({ permission }) => permission,
    ({ sourceId }) => sourceId,
  );

  return catalog
    .map(([application, items]): [string, EffectivePermission[]] => [
      application,
      items.flatMap(({ permission }) => effective.filter(({ id }) => id === permission).map(withSources)),
    ])
    .filter(([, items]) => items.length > 0);
}

const withSources = ({ id, scope, sources }: Held<Grant>): EffectivePermission => ({
  key: `${id} ${sources[0]!.sourceId}`,
  id,
  scope,
  sources: [
    ...mergeHeld(
      sources.filter(({ roleId }) => roleId),
      ({ roleId }) => roleId!,
      ({ sourceId }) => sourceId,
    ).map((role) => ({ key: role.sources[0]!.sourceId, roleId: role.id, scope: role.scope })),
    ...mergeHeld(
      sources.filter(({ roleId }) => !roleId),
      () => id,
      ({ sourceId }) => sourceId,
    ).map((direct) => ({ key: direct.sources[0]!.sourceId, scope: direct.scope })),
  ],
});
