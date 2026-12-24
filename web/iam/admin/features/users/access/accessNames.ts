import { applicationOf } from '../../../made-up';
import type { Scope } from '../../../shared/api/scope';
import { useFormat } from '../../../shared/format';
import { usePermissions, useRoles } from '../../roles/data';

export interface Item {
  id: string;
  kind: 'role' | 'permission';
  name: string;
  scope: Scope;
  sourceIds: string[];
  /** See `isRestricted`. */
  restricted?: boolean;
}

export function useAccessNames() {
  const format = useFormat();
  const roles = useRoles();
  const permissions = usePermissions();

  return {
    error: roles.error ?? permissions.error,
    pending: roles.isPending || permissions.isPending,
    role(id: string) {
      const role = roles.data?.find(({ roleId }) => roleId === id);

      return role ? format.role(role) : id;
    },
    permission(id: string) {
      const permission = permissions.data?.find((item) => item.permission === id);

      return permission ? format.permission(permission) : id;
    },
    application(id: string) {
      const permission = permissions.data?.find((item) => item.permission === id);

      return permission && applicationOf(permission);
    },
  };
}
