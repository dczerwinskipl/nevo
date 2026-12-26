import { applicationOf } from '../../../made-up';
import { usePermissions, useRoles } from './queries';

/** Roles and permissions by id. One that was deleted, or that the user may not see, is not there. */
export function useCatalog() {
  const roles = useRoles();
  const permissions = usePermissions();
  const permission = (id: string) => permissions.data?.find((item) => item.permission === id);

  return {
    error: roles.error ?? permissions.error,
    pending: roles.isPending || permissions.isPending,
    role: (id: string) => roles.data?.find(({ roleId }) => roleId === id),
    permission,
    /** The application that checks the permission. */
    application(id: string) {
      const known = permission(id);

      return known && applicationOf(known);
    },
  };
}
