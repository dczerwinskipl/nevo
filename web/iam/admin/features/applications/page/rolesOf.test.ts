import { expect, it } from 'vitest';

import type { Permission, Role } from '../../roles/read-model';
import { rolesOf } from './rolesOf';

const permission = (id: string, group: string) => ({ permission: id, group }) as Permission;
const role = (roleId: string, ...permissions: string[]) => ({ roleId, permissions }) as Role;

it('has the roles that allow something in the application', () => {
  const catalog = [permission('invoices.read', 'Invoices'), permission('documents.read', 'Documents')];
  const roles = [
    role('sales', 'invoices.read', 'documents.read'),
    role('archive', 'documents.read'),
    role('empty'),
  ];

  expect(rolesOf('Invoices', roles, catalog).map(({ roleId }) => roleId)).toEqual(['sales']);
});
