import { useQueries, useQuery } from '@tanstack/react-query';

import { reading } from '../../../shared/rights';
import { useUsers } from '../../users/read-model';
import { getAccess } from './api';
import { holdersOf } from './holders';

const access = (userId: string) => ({
  queryKey: ['access', userId],
  queryFn: reading('access', () => getAccess(userId)),
});

export const useAccess = (userId: string) => useQuery(access(userId));

/** One request for each user: the API has no list of accounts with their roles. */
export const useAccessOf = (userIds: string[]) =>
  useQueries({
    queries: userIds.map(access),
    combine: (results) => {
      const failed = results.filter(({ isLoadingError }) => isLoadingError);

      return {
        access: new Map(
          results.flatMap(({ data }, index) => (data ? [[userIds[index]!, data] as const] : [])),
        ),
        /** Some of it is not known. */
        error: failed[0]?.error ?? null,
        pending: results.some(({ isPending }) => isPending),
        refetch: () => Promise.all(failed.map(({ refetch }) => refetch())),
      };
    },
  });

/** The users with each role. After an error some of them may be missing. */
export function useHolders() {
  const users = useUsers();
  const { access, ...read } = useAccessOf(users.users.map(({ id }) => id));

  return {
    error: users.error ?? read.error,
    pending: users.pending || read.pending,
    refetch: () => (users.error ? users.refetch() : read.refetch()),
    holders: (roleId: string) => holdersOf(roleId, users.users, access),
  };
}
