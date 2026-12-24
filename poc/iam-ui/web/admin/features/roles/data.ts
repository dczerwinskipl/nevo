import { useQuery } from '@tanstack/react-query';

import { applicationOf } from '../../made-up';
import { reading } from '../../shared/rights';
import { listPermissions, listRoles, type Permission } from './api';

export const useRoles = () => useQuery({ queryKey: ['roles'], queryFn: reading('roles', listRoles) });

export const usePermissions = () =>
  useQuery({ queryKey: ['permissions'], queryFn: reading('permissions', listPermissions) });

/** The permissions in use, under the application that checks them. */
export const byApplication = (permissions: readonly Permission[]) =>
  [
    ...Map.groupBy(
      permissions.filter(({ status }) => status === 'Active'),
      applicationOf,
    ),
  ].sort(([a], [b]) =>
    // IAM's own permissions are the least common ones.
    a === 'nevo Identity' ? 1 : b === 'nevo Identity' ? -1 : a.localeCompare(b),
  );
