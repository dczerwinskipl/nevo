import { useQuery } from '@tanstack/react-query';
import { useMemo } from 'react';

import type { AuditEntry } from '../events/api';
import { useEvents } from '../events/data';
import { type Account, listAccounts } from './api';

export type Status = 'active' | 'locked' | 'invited' | 'inactive';

/** An account with what the event log knows about it: the account itself has no dates. */
export interface User {
  id: string;
  name: string;
  email: string;
  mfa: boolean;
  status: Status;
  /** Newest first. */
  events: AuditEntry[];
  lastSignIn?: string;
  passwordSetAt?: string;
}

export const useAccounts = () => useQuery({ queryKey: ['accounts'], queryFn: listAccounts });

const TARGET = 'user:';

/** Waits for the events, so a status does not change under the reader's eyes; works without them too. */
export function useUsers() {
  const accounts = useAccounts();
  const events = useEvents();
  const users = useMemo(() => {
    const byUser = Map.groupBy(events.data ?? [], ({ target }) => target ?? '');

    return (accounts.data ?? [])
      .map((account) => toUser(account, byUser.get(TARGET + account.accountId) ?? []))
      .sort((a, b) => a.name.localeCompare(b.name));
  }, [accounts.data, events.data]);

  return {
    users,
    error: accounts.error,
    pending: accounts.isPending || events.isPending,
    refetch: accounts.refetch,
  };
}

function toUser(account: Account, events: AuditEntry[]): User {
  const last = (...actions: string[]) => events.find(({ action }) => actions.includes(action))?.recordedAt;
  const lastSignIn = last('authentication.succeeded');
  const passwordSetAt = last('password.reset', 'password.changed', 'poc.admin-password-set');
  const invited = last('account.created') && !passwordSetAt && !lastSignIn;

  return {
    id: account.accountId,
    name: account.userName ?? account.accountId,
    email: account.email ?? '',
    mfa: account.mfaEnabled,
    status: account.isDeactivated
      ? 'inactive'
      : account.isLockedOut
        ? 'locked'
        : invited
          ? 'invited'
          : 'active',
    events,
    lastSignIn,
    passwordSetAt,
  };
}

export const subjectId = (target: string | null) =>
  target?.startsWith(TARGET) ? target.slice(TARGET.length) : undefined;
