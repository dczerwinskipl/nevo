import { usePermissions, useRoles } from './data';

/** The dimensions of everything a role allows. */
export function useRoleDimensions(roleId?: string): string[] {
  const roles = useRoles();
  const permissions = usePermissions();
  const allowed = roles.data?.find((role) => role.roleId === roleId)?.permissions ?? [];

  return [
    ...new Set(
      (permissions.data ?? [])
        .filter(({ permission }) => allowed.includes(permission))
        .flatMap(({ dimensions }) => dimensions),
    ),
  ];
}
