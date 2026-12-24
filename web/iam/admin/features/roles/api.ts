import { http } from '../../shared/api/http';

export interface Role {
  roleId: string;
  displayName: string;
  permissions: string[];
  isSystem: boolean;
}

export interface Permission {
  permission: string;
  displayName: string;
  group: string | null;
  dimensions: string[];
  status: string;
}

export const listRoles = () => http.get<Role[]>('/roles');

export const listPermissions = async () =>
  (await http.get<{ permissions: Permission[] }>('/catalog')).permissions;

export const createRole = (roleId: string, displayName: string, permissions: string[]) =>
  http.post<void>('/roles', { roleId, displayName, permissions });

export const changeRole = (roleId: string, permissions: string[]) =>
  http.post<void>('/roles/permissions', { roleId, permissions });
