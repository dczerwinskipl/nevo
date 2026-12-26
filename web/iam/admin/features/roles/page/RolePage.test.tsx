// @vitest-environment jsdom
import { act, cleanup, fireEvent, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';

import { startWithExample } from '../../../test-support/example';
import { iam } from '../../../test-support/iam';
import { renderPage } from '../../../test-support/render';
import { RolePage } from './RolePage';

vi.mock('../../../shared/api/http', async (original) => ({
  ...(await original<object>()),
  http: (await import('../../../test-support/iam')).iam,
}));

beforeEach(async () => {
  await startWithExample();
  renderPage('/roles/$roleId', RolePage, '/roles/sales');
  await screen.findByRole('button', { name: 'Remove invoices.read' });
});
afterEach(cleanup);

const click = (role: 'button' | 'tab', name: string) => {
  const element = screen.getByRole(role, { name });
  // The tabs of Nevo UI open with the press, not with the click after it.
  fireEvent.mouseDown(element, { button: 0 });
  fireEvent.click(element);
};
const openUsers = async () => {
  click('tab', 'Users');
  await screen.findByRole('link', { name: 'anna' });
};
const openPermissions = async () => {
  click('tab', 'Permissions');
  await screen.findByRole('heading', { name: 'Invoices' });
};
const takeAwayAndSave = () => {
  click('button', 'Remove invoices.read');
  click('button', 'Save changes');
};
const isGone = (name: string) => screen.queryByRole('button', { name }) === null;

it('keeps an unsaved change when the tab is changed', async () => {
  click('button', 'Remove invoices.read');
  await openUsers();
  await openPermissions();

  expect(isGone('Remove invoices.read')).toBe(true);
  expect(screen.getByRole('button', { name: 'Save changes' })).toHaveProperty('disabled', false);
  expect(iam.writes).toEqual([]);
});

it('goes on saving when the tab is changed', async () => {
  takeAwayAndSave();
  await waitFor(() => expect(iam.writes).toHaveLength(1));
  await openUsers();
  await openPermissions();

  expect(screen.getByRole('button', { name: 'Save changes' })).toHaveProperty('disabled', true);
  await openUsers();
  iam.answers['/roles'] = () => [{ roleId: 'sales', displayName: 'sales', permissions: [], isSystem: false }];
  await act(async () => iam.writes[0]!.accept());
  await screen.findByText('Permissions of sales changed');
  await openPermissions();

  expect(isGone('Remove invoices.read')).toBe(true);
  expect(isGone('Save changes')).toBe(true);
  expect(iam.writes).toMatchObject([
    { url: '/roles/permissions', body: { roleId: 'sales', permissions: [] } },
  ]);
});

it('says that a save was refused also after the tab was changed, and keeps the change', async () => {
  takeAwayAndSave();
  await waitFor(() => expect(iam.writes).toHaveLength(1));
  await openUsers();
  await act(async () => iam.writes[0]!.refuse(new Error('Somebody was faster')));
  await openPermissions();

  expect(screen.getByRole('alert').textContent).toContain('Somebody was faster');
  expect(isGone('Remove invoices.read')).toBe(true);
  click('button', 'Save changes');
  await waitFor(() => expect(iam.writes).toHaveLength(2));
  expect(iam.writes[1]!.body).toEqual(iam.writes[0]!.body);
});

it('goes back to the saved permissions and forgets the refusal', async () => {
  takeAwayAndSave();
  await waitFor(() => expect(iam.writes).toHaveLength(1));
  await act(async () => iam.writes[0]!.refuse(new Error('Somebody was faster')));
  await screen.findByRole('alert');
  click('button', 'Cancel');

  expect(screen.queryByRole('alert')).toBeNull();
  expect(isGone('Remove invoices.read')).toBe(false);
  expect(isGone('Save changes')).toBe(true);
});

it('cannot be changed while it is being saved', async () => {
  takeAwayAndSave();
  await waitFor(() => expect(iam.writes).toHaveLength(1));

  await waitFor(() =>
    expect(screen.getByRole('combobox', { name: 'Permissions in Invoices' })).toHaveProperty(
      'disabled',
      true,
    ),
  );
  click('button', 'Save changes');
  expect(iam.writes).toHaveLength(1);
});

it('says how many people a change is about', async () => {
  click('button', 'Remove invoices.read');

  await screen.findByText('This changes the access of 2 people');
});
