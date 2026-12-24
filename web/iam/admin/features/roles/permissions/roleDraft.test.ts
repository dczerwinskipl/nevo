import { expect, it } from 'vitest';

import { allowOf, isChanged } from './roleDraft';

const role = { roleId: 'sales', displayName: 'Sales', isSystem: false, permissions: ['a.read', 'b.read'] };

it('is changed only when it allows something else', () => {
  expect(isChanged(role, new Set(['b.read', 'a.read']))).toBe(false);
  expect(isChanged(role, new Set(['a.read']))).toBe(true);
  expect(isChanged(role, new Set(['a.read', 'b.write']))).toBe(true);
});

it('changes the permissions of one application only', () => {
  expect([...allowOf(new Set(role.permissions), ['a.read', 'a.write'], ['a.write'])]).toEqual([
    'b.read',
    'a.write',
  ]);
  expect([...allowOf(new Set(role.permissions), ['a.read', 'a.write'], [])]).toEqual(['b.read']);
});
