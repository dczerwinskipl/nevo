import { applicationOf } from '../../made-up';
import { useFormat } from '../../shared/format';
import { usePermissions, useRoles } from './data';

/** The names of roles and permissions known by id. A deleted one, or one the user may not see, stays an id. */
export function useCatalogNames() {
  const format = useFormat();
  const roles = useRoles();
  const permissions = usePermissions();
  const permissionOf = (id: string) => permissions.data?.find(({ permission }) => permission === id);

  return {
    error: roles.error ?? permissions.error,
    pending: roles.isPending || permissions.isPending,
    role(id: string) {
      const role = roles.data?.find(({ roleId }) => roleId === id);

      return role ? format.role(role) : id;
    },
    permission(id: string) {
      const permission = permissionOf(id);

      return permission ? format.permission(permission) : id;
    },
    /** The application that checks the permission. */
    application(id: string) {
      const permission = permissionOf(id);

      return permission && applicationOf(permission);
    },
  };
}
