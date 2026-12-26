import type { Permission } from '../../roles/read-model';

/** The dimensions of everything a role allows: what has to be said when the role is given. */
export const dimensionsOf = (
  allowed: readonly string[],
  catalog: readonly Pick<Permission, 'permission' | 'dimensions'>[],
): string[] => [
  ...new Set(
    catalog.filter(({ permission }) => allowed.includes(permission)).flatMap(({ dimensions }) => dimensions),
  ),
];
