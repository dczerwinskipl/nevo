import { useQuery } from '@tanstack/react-query';
import { useMemo } from 'react';

import { reading } from '../../shared/rights';
import type { AuditEntry } from '../events/api';
import { useEvents } from '../events/data';
import { listAccounts } from './api';
import { toUser } from './toUser';

/** `reset`: an administrator reset the password and the user has not set a new one yet. */
export type Status = 'active' | 'locked' | 'invited' | 'reset' | 'inactive';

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
  /** Absent when there is no password now. */
  passwordSetAt?: string;
  /** The newest link to set a password. */
  linkSentAt?: string;
}

export const useAccounts = () =>
  useQuery({ queryKey: ['accounts'], queryFn: reading('users', listAccounts) });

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

export const subjectId = (target: string | null) =>
  target?.startsWith(TARGET) ? target.slice(TARGET.length) : undefined;
