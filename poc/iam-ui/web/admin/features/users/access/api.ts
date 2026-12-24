import { http } from '../../../shared/api/http';
import type { Scope, Subject } from '../../../shared/api/scope';

export interface Assignment {
  assignmentId: string;
  roleId: string;
  scope: Scope;
  /** The permissions of the role that apply to less than the role does. The console cannot set them. */
  restrictions: Record<string, Scope>;
}

export interface Access {
  assignments: Assignment[];
  grants: { grantId: string; permission: string; scope: Scope }[];
  /** What the user can really do, and thanks to what. The source id is that of the assignment or of the grant. */
  effectiveGrants: { permission: string; scope: Scope; roleId: string | null; sourceId: string }[];
}

/** Assigned again a role would lose its restrictions and give more, so the console does not change where it applies. */
export const isRestricted = (assignments: readonly Assignment[]) =>
  assignments.some(({ restrictions }) => Object.keys(restrictions).length > 0);

export const user = (id: string): Subject => ({ kind: 'user', id });

export const getAccess = (id: string) => http.get<Access>('/access', { params: user(id) });

export const assignRole = (accountId: string, roleId: string, scope: Scope) =>
  http.post<void>('/assignments', { subject: user(accountId), roleId, scope });

export const revokeAssignment = (assignmentId: string) =>
  http.post<void>('/assignments/revoke', { assignmentId });

export const grantPermission = (accountId: string, permission: string, scope: Scope) =>
  http.post<void>('/grants', { subject: user(accountId), permission, scope });

export const revokeGrant = (grantId: string) => http.post<void>('/grants/revoke', { grantId });
