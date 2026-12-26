import { useCatalog, usePermissions } from '../../roles/read-model';
import { dimensionsOf } from './roleDimensions';

export function useRoleDimensions(roleId: string): string[] {
  const { role } = useCatalog();
  const permissions = usePermissions();

  return dimensionsOf(role(roleId)?.permissions ?? [], permissions.data ?? []);
}
