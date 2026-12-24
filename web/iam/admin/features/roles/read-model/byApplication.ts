import { applicationOf } from '../../../made-up';
import type { Permission } from './api';

/** The permissions in use, under the application that checks them. */
export const byApplication = (permissions: readonly Permission[]): [application: string, Permission[]][] =>
  [
    ...Map.groupBy(
      permissions.filter(({ status }) => status === 'Active'),
      applicationOf,
    ),
  ].sort(([a], [b]) =>
    // IAM's own permissions are the least common ones.
    a === 'nevo Identity' ? 1 : b === 'nevo Identity' ? -1 : a.localeCompare(b),
  );
