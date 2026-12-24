import { useAccessOf } from '../../access';
import { useCatalogNames } from '../../roles';
import type { User } from '../toUser';

/** The roles of each user. A role given twice is there once. */
export function useRoleNames(users: User[]): ReadonlyMap<string, string[]> {
  const names = useCatalogNames();
  const access = useAccessOf(users.map(({ id }) => id));

  return new Map(
    [...access].map(([id, { assignments }]) => [
      id,
      [...new Set(assignments.map(({ roleId }) => names.role(roleId)))],
    ]),
  );
}
