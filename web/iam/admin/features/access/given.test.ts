import { expect, it } from 'vitest';

import type { Scope } from '../../shared/api/scope';
import { canChangeScope, givenPermission, givenRole } from './given';
import type { Assignment } from './read-model';

const company: Scope = { dimensions: { company: { values: ['Nordwind'], unrestricted: false } } };
const assignment = (assignmentId: string, restrictions = {}): Assignment => ({
  assignmentId,
  roleId: 'sales',
  scope: company,
  restrictions,
});
const role = (...sources: Assignment[]) => givenRole({ id: 'sales', scope: company, sources }, 'Sales');

it('keeps everything that gives the role, so all of it can be removed', () => {
  expect(role(assignment('1'), assignment('2'))).toMatchObject({ kind: 'role', sourceIds: ['1', '2'] });
});

it('can change where a role applies unless a part of it applies to less', () => {
  expect(canChangeScope(role(assignment('1')))).toBe(true);
  expect(canChangeScope(role(assignment('1'), assignment('2', { 'invoices.read': company })))).toBe(false);
});

it('has nothing to change without dimensions', () => {
  const scope: Scope = { dimensions: {} };
  const sources = [{ grantId: '1', permission: 'reports.read', scope }];

  expect(canChangeScope(givenPermission({ id: 'reports.read', scope, sources }, 'Reports'))).toBe(false);
});
