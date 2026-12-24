import { http } from '../../../shared/api/http';
import { type Scope, userSubject } from '../../../shared/api/scope';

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

export const getAccess = (userId: string) => http.get<Access>('/access', { params: userSubject(userId) });
