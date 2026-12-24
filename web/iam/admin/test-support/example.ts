import type { Access } from '../features/access/read-model';
import type { Permission, Role } from '../features/roles/read-model';
import type { Account } from '../features/users/read-model/api';
import { loadProfile } from '../shared/profile';
import { iam } from './iam';

const everything = [
  'iam.accounts.read',
  'iam.accounts.manage',
  'iam.clients.manage',
  'iam.roles.read',
  'iam.roles.manage',
  'iam.catalog.read',
  'iam.access.read',
  'iam.access.manage',
  'iam.audit.read',
];

const permission = (id: string, group: string): Permission => ({
  permission: id,
  displayName: id,
  group,
  dimensions: [],
  status: 'Active',
});

const role = (roleId: string, permissions: string[]): Role => ({
  roleId,
  displayName: roleId,
  permissions,
  isSystem: false,
});

const account = (accountId: string): Account => ({
  accountId,
  userName: accountId,
  email: `${accountId}@example.org`,
  isDeactivated: false,
  isLockedOut: false,
  mfaEnabled: false,
});

/** Two roles, and two users who both have the first one. The signed-in user may do everything. */
export async function startWithExample() {
  const everywhere = { dimensions: {} };
  const access = (userId: string): Access => ({
    assignments: [{ assignmentId: `${userId}-sales`, roleId: 'sales', scope: everywhere, restrictions: {} }],
    grants: [],
    effectiveGrants: [],
  });
  iam.writes = [];
  iam.answers = {
    '/me': () => ({
      userName: 'admin',
      email: null,
      mfaEnabled: false,
      permissions: everything.map((id) => ({
        permission: id,
        displayName: id,
        group: null,
        scope: everywhere,
      })),
    }),
    '/roles': () => [role('sales', ['invoices.read']), role('accounting', ['invoices.write'])],
    '/catalog': () => ({
      permissions: [
        permission('invoices.read', 'Invoices'),
        permission('invoices.write', 'Invoices'),
        permission('invoices.approve', 'Invoices'),
      ],
    }),
    '/audit': () => [],
    '/accounts': () => [account('anna'), account('jan')],
    '/access': ({ id }) => access(String(id)),
  };
  await loadProfile();
}
