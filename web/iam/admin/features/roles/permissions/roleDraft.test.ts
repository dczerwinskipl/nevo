import { expect, it } from 'vitest';

import { choose, isChanged, withChanges } from './roleDraft';

const none = new Map<string, boolean>();
const invoices = ['invoices.read', 'invoices.approve'];
const permissions = ['invoices.read', 'orders.read'];

it('changes the permissions of one application only', () => {
  const changes = choose(permissions, none, invoices, ['invoices.approve']);

  expect([...withChanges(permissions, changes)]).toEqual(['orders.read', 'invoices.approve']);
  expect(isChanged(permissions, changes)).toBe(true);
});

it('is no change to take a permission away and add it again', () => {
  const without = choose(permissions, none, invoices, []);

  expect(isChanged(permissions, choose(permissions, without, invoices, ['invoices.read']))).toBe(false);
});

it('keeps the changes when IAM returns the same permissions in another order', () => {
  const changes = choose(permissions, none, invoices, invoices);

  expect(withChanges(permissions.toReversed(), changes)).toEqual(new Set([...permissions, ...invoices]));
});

it('keeps the changes and what somebody else changed in the meantime', () => {
  const changes = choose(permissions, none, invoices, invoices);

  expect(withChanges(['invoices.read', 'reports.export'], changes)).toEqual(
    new Set(['invoices.read', 'reports.export', 'invoices.approve']),
  );
});

it('has nothing to save when somebody else made the same change', () => {
  const changes = choose(permissions, none, invoices, invoices);

  expect(isChanged([...permissions, 'invoices.approve'], changes)).toBe(false);
});
