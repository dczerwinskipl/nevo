import { useQueries, useQuery } from '@tanstack/react-query';

import { may, reading } from '../../shared/rights';
import { useUsers } from '../users';
import { type Access, getAccess } from './api';
import { mergeHeld } from './held';

const access = (id: string) => ({
  queryKey: ['access', id],
  queryFn: reading('access', () => getAccess(id)),
});

export const useAccess = (id: string) => useQuery(access(id));

/** One request for each user: the API has no list of accounts with their roles. */
export const useAccessOf = (ids: string[]): ReadonlyMap<string, Access> =>
  useQueries({
    queries: ids.map(access),
    combine: (results) =>
      new Map(results.flatMap(({ data }, index) => (data ? [[ids[index]!, data] as const] : []))),
  });

/** The users with each role. A person who got it twice is there once. */
export function useHolders() {
  const { pending, users } = useUsers();
  const access = useAccessOf(users.map(({ id }) => id));

  return {
    pending: pending || (may('access') && access.size < users.length),
    holders: (roleId: string) =>
      users.flatMap((user) => {
        const held = mergeHeld(
          (access.get(user.id)?.assignments ?? []).filter((item) => item.roleId === roleId),
          (item) => item.roleId,
          (item) => item.assignmentId,
        );

        return held.map((item) => ({ ...item, user }));
      }),
  };
}
