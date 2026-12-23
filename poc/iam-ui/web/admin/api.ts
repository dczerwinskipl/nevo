import { bearerTokenCredentials, createHttpClient, isHttpClientError } from '@nevo/http-client';

import { authority, currentToken } from './session';

const http = createHttpClient({
  baseURL: `${authority}/iam`,
  credentials: bearerTokenCredentials(currentToken),
});

export interface Account {
  accountId: string;
  userName: string | null;
  email: string | null;
  isDeactivated: boolean;
  isLockedOut: boolean;
  mfaEnabled: boolean;
}

export interface Client {
  clientId: string;
  displayName: string | null;
  type: string | null;
  grantTypes: string[];
  redirectUris: string[];
  postLogoutRedirectUris: string[];
}

export interface Subject {
  kind: string;
  id: string;
}

export interface Scope {
  dimensions: Record<string, { values: string[] | null; unrestricted: boolean }>;
}

export interface Access {
  assignments: { assignmentId: string; roleId: string; scope: Scope }[];
  grants: { grantId: string; permission: string; scope: Scope }[];
  /** What the user can really do, and thanks to what. The source id is that of the assignment or of the grant. */
  effectiveGrants: { permission: string; scope: Scope; roleId: string | null; sourceId: string }[];
}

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

export interface AuditEntry {
  id: string;
  action: string;
  outcome: string;
  actor: Subject | null;
  target: string | null;
  reasonCode: string | null;
  details: Record<string, string> | null;
  recordedAt: string;
}

export const user = (id: string): Subject => ({ kind: 'user', id });

export const listAccounts = () => http.get<Account[]>('/accounts', { params: { take: 500 } });
export const listClients = () => http.get<Client[]>('/clients', { params: { take: 500 } });
export const listRoles = () => http.get<Role[]>('/roles');
export const listPermissions = async () =>
  (await http.get<{ permissions: Permission[] }>('/catalog')).permissions;
export const getAccess = (id: string) => http.get<Access>('/access', { params: user(id) });

/** The API gives the log oldest first and cannot filter it, so the console reads all of it, newest first. */
export async function listEvents(): Promise<AuditEntry[]> {
  const size = 1000;
  const entries = new Map<string, AuditEntry>();
  for (let from: string | undefined, page = 0; page < 20; page++) {
    const next = await http.get<AuditEntry[]>('/audit', { params: { from, take: size } });
    next.forEach((entry) => entries.set(entry.id, entry));
    if (next.length < size || next.at(-1)!.recordedAt === from) {
      break;
    }
    from = next.at(-1)!.recordedAt;
  }

  return [...entries.values()].reverse();
}

export const createAccount = (accountId: string, userName: string, email: string) =>
  http.post<void>('/accounts', { accountId, userName, email });
export const changeAccount = (
  change: 'deactivate' | 'reactivate' | 'delete' | 'reset-password' | 'reset-mfa' | 'revoke-sessions',
  accountId: string,
) => http.post<void>(`/accounts/${change}`, { accountId });
export const assignRole = (accountId: string, roleId: string, scope: Scope) =>
  http.post<void>('/assignments', { subject: user(accountId), roleId, scope });
export const revokeAssignment = (assignmentId: string) =>
  http.post<void>('/assignments/revoke', { assignmentId });
export const grantPermission = (accountId: string, permission: string, scope: Scope) =>
  http.post<void>('/grants', { subject: user(accountId), permission, scope });
export const createRole = (roleId: string, displayName: string, permissions: string[]) =>
  http.post<void>('/roles', { roleId, displayName, permissions });
export const changeRole = (roleId: string, permissions: string[]) =>
  http.post<void>('/roles/permissions', { roleId, permissions });

/** The answer is the only place that ever has the secret. */
interface Secret {
  clientId: string;
  clientSecret: string | null;
}
export const registerClient = (client: {
  clientId: string;
  displayName: string;
  confidential: boolean;
  grantTypes: string[];
  redirectUris: string[];
  postLogoutRedirectUris: string[];
}) => http.post<Secret>('/clients', { ...client, scopes: [] });
export const rotateSecret = (clientId: string) => http.post<Secret>('/clients/rotate-secret', { clientId });
export const changeRedirects = (clientId: string, redirectUris: string[]) =>
  http.post<void>('/clients/redirect-uris', { clientId, redirectUris });
export const deleteClient = (clientId: string) => http.post<void>('/clients/delete', { clientId });

export const revokeGrant = (grantId: string) => http.post<void>('/grants/revoke', { grantId });

export const statusOf = (error: unknown) => (isHttpClientError(error) ? error.status : undefined);

/** What IAM says about a refusal, in English only: the API has no codes to translate. */
export function reasonOf(error: Error): string {
  const detail = isHttpClientError(error) && (error.data as { detail?: unknown } | undefined)?.detail;

  return typeof detail === 'string' ? detail : error.message;
}
