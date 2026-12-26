import { useFormat } from '../../../shared/format';
import { useRoles } from '../../roles/read-model';

/** The roles to choose from: id and name, by name. */
export function useRoleOptions() {
  const format = useFormat();
  const roles = useRoles();

  return (roles.data ?? [])
    .map((role) => [role.roleId, format.role(role)] as const)
    .sort((a, b) => a[1].localeCompare(b[1]));
}
