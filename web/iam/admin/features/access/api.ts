import { http } from '../../shared/api/http';
import { type Scope, userSubject } from '../../shared/api/scope';

export const assignRole = (userId: string, roleId: string, scope: Scope) =>
  http.post<void>('/assignments', { subject: userSubject(userId), roleId, scope });

export const revokeAssignment = (assignmentId: string) =>
  http.post<void>('/assignments/revoke', { assignmentId });

export const grantPermission = (userId: string, permission: string, scope: Scope) =>
  http.post<void>('/grants', { subject: userSubject(userId), permission, scope });

export const revokeGrant = (grantId: string) => http.post<void>('/grants/revoke', { grantId });
