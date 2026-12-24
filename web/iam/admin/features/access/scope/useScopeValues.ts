import { useUsers } from '../../users';
import { useAccessOf } from '../data';

/** The values already used in each dimension, for example the companies: IAM has no list of them. */
export function useScopeValues(): ReadonlyMap<string, string[]> {
  const { users } = useUsers();
  const values = new Map<string, Set<string>>();
  for (const { assignments, grants } of useAccessOf(users.map(({ id }) => id)).values()) {
    for (const { scope } of [...assignments, ...grants]) {
      for (const [dimension, limit] of Object.entries(scope.dimensions)) {
        const known = values.get(dimension) ?? new Set();
        limit.values?.forEach((value) => known.add(value));
        values.set(dimension, known);
      }
    }
  }

  return new Map(
    [...values].map(([dimension, known]) => [dimension, [...known].sort((a, b) => a.localeCompare(b))]),
  );
}
