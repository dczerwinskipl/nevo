// @vitest-environment jsdom
import { act, cleanup, renderHook, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';

import { startWithExample } from '../../../test-support/example';
import { iam } from '../../../test-support/iam';
import { createSurroundings } from '../../../test-support/render';
import { type Role, rolesKey, useRoles } from '../read-model';
import { useRoleEdit } from './useRoleEdit';

vi.mock('../../../shared/api/http', async (original) => ({
  ...(await original<object>()),
  http: (await import('../../../test-support/iam')).iam,
}));

const invoices = ['invoices.read', 'invoices.write', 'invoices.approve'];

beforeEach(startWithExample);
afterEach(cleanup);

/** The way the page uses it: one instance, and the role comes from the address. */
async function openRole(roleId: string) {
  const { queries, Surroundings } = createSurroundings();
  const { rerender, result } = renderHook(
    ({ roleId }) => useRoleEdit(useRoles().data?.find((role) => role.roleId === roleId)),
    { initialProps: { roleId }, wrapper: Surroundings },
  );
  await waitFor(() => expect(result.current.allowed.size).toBe(1));

  return {
    edit: () => result.current,
    choose: (...next: string[]) => act(() => result.current.choose(invoices, next)),
    /** Until the request is on its way. */
    save: async () => {
      act(() => result.current.save());
      await waitFor(() => expect(result.current.saving).toBe(true));
    },
    open: (next: string) => rerender({ roleId: next }),
    saved: (id: string) =>
      queries.getQueryData<Role[]>(rolesKey)?.find((role) => role.roleId === id)?.permissions,
    reload: () => act(() => queries.invalidateQueries({ queryKey: rolesKey })),
  };
}

it('leaves out a change made while the role is being saved', async () => {
  const { choose, edit, save } = await openRole('sales');
  choose('invoices.read', 'invoices.write');
  await save();
  choose('invoices.approve');
  await act(async () => edit().save());

  expect([...edit().allowed]).toEqual(['invoices.read', 'invoices.write']);
  expect(iam.writes.map(({ body }) => body)).toEqual([
    { roleId: 'sales', permissions: ['invoices.read', 'invoices.write'] },
  ]);
});

it('shows the new permissions at once, without the old ones in between', async () => {
  const { choose, edit, save } = await openRole('sales');
  choose('invoices.write');
  await save();
  const states: string[][] = [];
  // The answer with the new state never comes, so only what the save itself did is seen.
  iam.answers['/roles'] = () => new Promise(() => undefined);
  iam.writes[0]!.accept();
  await waitFor(() => {
    states.push([...edit().allowed]);
    expect(edit().changed).toBe(false);
  });

  expect(new Set(states.map(String))).toEqual(new Set(['invoices.write']));
});

it('is about the role that was sent, also when another one is open by then', async () => {
  const { choose, edit, open, save, saved } = await openRole('sales');
  choose('invoices.write');
  await save();
  open('accounting');

  expect(edit()).toMatchObject({ changed: false, saving: false });
  choose('invoices.approve');
  iam.answers['/roles'] = () => new Promise(() => undefined);
  await act(async () => iam.writes[0]!.accept());

  expect(saved('sales')).toEqual(['invoices.write']);
  expect(saved('accounting')).toEqual(['invoices.write']);
  expect([...edit().allowed]).toEqual(['invoices.approve']);
  expect(edit().changed).toBe(true);
});

it('does not show the refusal of one role on another', async () => {
  const { choose, edit, open, save } = await openRole('sales');
  choose('invoices.write');
  await save();
  open('accounting');
  await act(async () => iam.writes[0]!.refuse(new Error('refused')));
  open('sales');
  await waitFor(() => expect(edit().error?.message).toBe('refused'));
  open('accounting');

  expect(edit().error).toBeNull();
});

it('keeps the change on top of permissions that were loaded again', async () => {
  const { choose, edit, reload } = await openRole('sales');
  choose('invoices.read', 'invoices.write');
  iam.answers['/roles'] = () => [
    { roleId: 'sales', displayName: 'sales', permissions: ['invoices.approve'], isSystem: false },
  ];
  await reload();

  await waitFor(() => expect([...edit().allowed]).toEqual(['invoices.approve', 'invoices.write']));
  expect(edit().changed).toBe(true);
});

it('keeps a change made after another role was saved in between', async () => {
  const { choose, edit, open, save } = await openRole('sales');
  choose('invoices.write');
  await save();
  open('accounting');
  choose('invoices.approve');
  await save();
  open('sales');
  choose('invoices.read', 'invoices.approve');
  iam.answers['/roles'] = () => new Promise(() => undefined);
  await act(async () => iam.writes[0]!.accept());

  await waitFor(() => expect([...edit().allowed]).toContain('invoices.approve'));
  expect(edit().changed).toBe(true);
});

it('can be changed again as soon as it is saved, while everything else is still being loaded', async () => {
  const { choose, edit, save } = await openRole('sales');
  choose('invoices.write');
  await save();
  iam.answers['/roles'] = () => new Promise(() => undefined);
  await act(async () => iam.writes[0]!.accept());

  await waitFor(() => expect(edit().saving).toBe(false));
});

it('forgets the refusal when the change is taken back by hand', async () => {
  const { choose, edit, save } = await openRole('sales');
  choose('invoices.read', 'invoices.write');
  await save();
  await act(async () => iam.writes[0]!.refuse(new Error('refused')));
  await waitFor(() => expect(edit().error?.message).toBe('refused'));
  choose('invoices.read');

  expect(edit()).toMatchObject({ changed: false, error: null });
});
