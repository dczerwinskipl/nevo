import type { Scope } from '../../../shared/api/scope';
import type { Assignment } from './api';

/** A role or a permission a user holds, put together from everything that gives it. */
export interface Held<T> {
  id: string;
  scope: Scope;
  sources: T[];
}

/** The same thing held twice is one thing with both scopes. With more than one dimension that would not be the same access. */
export function mergeHeld<T extends { scope: Scope }>(
  items: readonly T[],
  idOf: (item: T) => string,
  sourceOf: (item: T) => string,
): Held<T>[] {
  const single = (item: T) => Object.keys(item.scope.dimensions).length <= 1;
  const groups = Map.groupBy(items, (item) =>
    single(item) ? idOf(item) : `${idOf(item)} ${sourceOf(item)}`,
  );

  return [...groups.values()].map((sources) => ({
    id: idOf(sources[0]!),
    scope: union(sources.map(({ scope }) => scope)),
    sources,
  }));
}

/** The roles of a user. One given twice is there once. */
export const heldRoles = (assignments: readonly Assignment[]) =>
  mergeHeld(
    assignments,
    ({ roleId }) => roleId,
    ({ assignmentId }) => assignmentId,
  );

function union(scopes: Scope[]): Scope {
  if (scopes.length === 1) {
    return scopes[0]!;
  }
  const ids = new Set(scopes.flatMap(({ dimensions }) => Object.keys(dimensions)));

  return {
    dimensions: Object.fromEntries(
      [...ids].map((id) => {
        const limits = scopes.map(({ dimensions }) => dimensions[id]);
        const unrestricted = limits.some((limit) => limit?.unrestricted);
        const values = [...new Set(limits.flatMap((limit) => limit?.values ?? []))].sort((a, b) =>
          a.localeCompare(b),
        );

        return [id, { unrestricted, values: unrestricted ? null : values }];
      }),
    ),
  };
}
