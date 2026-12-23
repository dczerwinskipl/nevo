import { useQueries, useQuery } from '@tanstack/react-query';
import { useMemo } from 'react';

import {
  getAccess,
  listAccounts,
  listClients,
  listEvents,
  listPermissions,
  listRoles,
  type Access,
  type Account,
  type AuditEntry,
  type Client,
  type Permission,
  type Scope,
} from './api';
import { applicationOf } from './made-up';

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
export const useEvents = () => useQuery({ queryKey: ['events'], queryFn: listEvents });
export const useRoles = () => useQuery({ queryKey: ['roles'], queryFn: listRoles });
export const useClients = () => useQuery({ queryKey: ['clients'], queryFn: listClients });
export const usePermissions = () => useQuery({ queryKey: ['permissions'], queryFn: listPermissions });

const access = (id: string) => ({ queryKey: ['access', id], queryFn: () => getAccess(id) });
export const useAccess = (id: string) => useQuery(access(id));

/** One request for each user: the API has no list of accounts with their roles. */
export const useAccessOf = (ids: string[]): ReadonlyMap<string, Access> =>
  useQueries({
    queries: ids.map(access),
    combine: (results) =>
      new Map(results.flatMap(({ data }, index) => (data ? [[ids[index]!, data] as const] : []))),
  });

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

/** The users with each role. A person who got it twice is there once. */
export function useHolders() {
  const { pending, users } = useUsers();
  const access = useAccessOf(users.map(({ id }) => id));

  return {
    pending: pending || access.size < users.length,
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

/** The permissions in use, under the application that checks them. */
export const byApplication = (permissions: readonly Permission[]) =>
  [...Map.groupBy(permissions.filter(({ status }) => status === 'Active'), applicationOf)].sort(([a], [b]) =>
    // IAM's own permissions are the least common ones.
    a === 'nevo Identity' ? 1 : b === 'nevo Identity' ? -1 : a.localeCompare(b),
  );

export type ClientKind = 'web' | 'browser' | 'service';
export const kindOf = ({ grantTypes, type }: Client): ClientKind =>
  grantTypes.includes('authorization_code') ? (type === 'public' ? 'browser' : 'web') : 'service';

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
  const last = (...actions: string[]) =>
    events.find(({ action }) => actions.includes(action))?.recordedAt;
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
