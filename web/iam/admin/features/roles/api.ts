import { http } from '../../shared/api/http';

export const createRole = (roleId: string, displayName: string, permissions: string[]) =>
  http.post<void>('/roles', { roleId, displayName, permissions });

export const changeRole = (roleId: string, permissions: string[]) =>
  http.post<void>('/roles/permissions', { roleId, permissions });
