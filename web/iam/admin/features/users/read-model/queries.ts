import { useQuery } from '@tanstack/react-query';
import { useMemo } from 'react';

import { userTarget } from '../../../shared/api/scope';
import { reading } from '../../../shared/rights';
import { useEvents } from '../../events/read-model';
import { listAccounts } from './api';
import { toUser } from './toUser';

/** A new account is there before the rest of an invitation is done. */
export const accountsKey = ['accounts'];

export const useAccounts = () => useQuery({ queryKey: accountsKey, queryFn: reading('users', listAccounts) });

/** Waits for the events, so a status does not change under the reader's eyes; works without them too. */
export function useUsers() {
  const accounts = useAccounts();
  const events = useEvents();
  const users = useMemo(() => {
    const byUser = Map.groupBy(events.data ?? [], ({ target }) => target ?? '');

    return (accounts.data ?? [])
      .map((account) => toUser(account, byUser.get(userTarget(account.accountId)) ?? []))
      .sort((a, b) => a.name.localeCompare(b.name));
  }, [accounts.data, events.data]);

  return {
    users,
    error: accounts.error,
    pending: accounts.isPending || events.isPending,
    refetch: accounts.refetch,
  };
}
