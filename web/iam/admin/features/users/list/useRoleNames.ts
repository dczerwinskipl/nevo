import { useFormat } from '../../../shared/format';
import { useAccessOf } from '../../access/read-model';
import { useCatalog } from '../../roles/read-model';
import type { User } from '../read-model';

/** The roles of each user. A role given twice is there once. */
export function useRoleNames(users: User[]): ReadonlyMap<string, string[]> {
  const format = useFormat();
  const catalog = useCatalog();
  const { access } = useAccessOf(users.map(({ id }) => id));

  return new Map(
    [...access].map(([id, { assignments }]) => [
      id,
      [...new Set(assignments.map(({ roleId }) => format.role(catalog.role(roleId) ?? roleId)))],
    ]),
  );
}
