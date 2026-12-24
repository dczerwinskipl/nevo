import { expect, it } from 'vitest';

import { byApplication } from './byApplication';

const permission = (id: string, group: string, status = 'Active') => ({
  permission: id,
  displayName: id,
  group,
  dimensions: [],
  status,
});

it('puts the permissions in use under their applications, those of IAM last', () => {
  const groups = byApplication([
    permission('iam.roles.read', 'IAM'),
    permission('orders.read', 'Zamówienia'),
    permission('invoices.read', 'Faktury'),
    permission('invoices.old', 'Faktury', 'Retired'),
  ]);

  expect(groups.map(([application, items]) => [application, items.map((item) => item.permission)])).toEqual([
    ['Faktury', ['invoices.read']],
    ['Zamówienia', ['orders.read']],
    ['nevo Identity', ['iam.roles.read']],
  ]);
});
