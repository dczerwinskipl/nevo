import { applicationOf } from '../../../made-up';
import type { Permission, Role } from '../../roles/read-model';

/** The roles that allow something in the application. */
export function rolesOf(application: string, roles: readonly Role[], catalog: readonly Permission[]): Role[] {
  const own = new Set(
    catalog
      .filter((permission) => applicationOf(permission) === application)
      .map(({ permission }) => permission),
  );

  return roles.filter(({ permissions }) => permissions.some((permission) => own.has(permission)));
}
