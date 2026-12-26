import { expect, it } from 'vitest';

import type { Scope } from '../../../shared/api/scope';
import { effectiveAccess } from './effective';

const company = (...values: string[]): Scope => ({
  dimensions: { company: { values, unrestricted: false } },
});
const permission = (id: string) => ({
  permission: id,
  displayName: id,
  group: null,
  dimensions: ['company'],
  status: 'Active',
});
const catalog: Parameters<typeof effectiveAccess>[1] = [
  ['Faktury', [permission('invoices.read'), permission('invoices.approve')]],
  ['nevo Identity', [permission('iam.roles.read')]],
];
const grant = (id: string, sourceId: string, roleId: string | null, ...companies: string[]) => ({
  permission: id,
  sourceId,
  roleId,
  scope: company(...companies),
});

it('lists only the applications where the user can do something', () => {
  const access = effectiveAccess(
    [grant('invoices.approve', '1', 'sales', 'Alfa'), grant('invoices.old', '1', 'sales', 'Alfa')],
    catalog,
  );

  expect(access.map(([application, items]) => [application, items.map(({ id }) => id)])).toEqual([
    ['Faktury', ['invoices.approve']],
  ]);
});

it('adds up a permission and keeps what each role and the user themselves got', () => {
  const [[, items]] = effectiveAccess(
    [
      grant('invoices.read', '1', 'sales', 'Alfa'),
      grant('invoices.read', '2', 'sales', 'Baltic'),
      grant('invoices.read', '3', null, 'Nordwind'),
    ],
    catalog,
  ) as [ReturnType<typeof effectiveAccess>[number]];

  expect(items).toEqual([
    {
      key: 'invoices.read 1',
      id: 'invoices.read',
      scope: company('Alfa', 'Baltic', 'Nordwind'),
      sources: [
        { key: '1', roleId: 'sales', scope: company('Alfa', 'Baltic') },
        { key: '3', scope: company('Nordwind') },
      ],
    },
  ]);
});

it('tells apart two permissions of one role', () => {
  const [[, items]] = effectiveAccess(
    [grant('invoices.read', '1', 'sales'), grant('invoices.approve', '1', 'sales')],
    catalog,
  ) as [ReturnType<typeof effectiveAccess>[number]];

  expect(new Set(items.map(({ key }) => key)).size).toBe(2);
});
