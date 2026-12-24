// @vitest-environment jsdom
import { cleanup, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';

import { startWithExample } from '../../../test-support/example';
import { iam } from '../../../test-support/iam';
import { renderPage } from '../../../test-support/render';
import { useRoles } from '../read-model';
import { RoleList } from './RoleList';

vi.mock('../../../shared/api/http', async (original) => ({
  ...(await original<object>()),
  http: (await import('../../../test-support/iam')).iam,
}));

beforeEach(startWithExample);
afterEach(cleanup);

function Roles() {
  const roles = useRoles();

  return roles.data ? <RoleList roles={roles.data} onAction={() => undefined} /> : null;
}

it('says how many people have a role', async () => {
  renderPage('/roles', Roles, '/roles');

  await screen.findByText('2 people');
  expect(screen.getByText('0 people')).toBeDefined();
});

it('says no number until the access of everybody is known', async () => {
  const answer = iam.answers['/access']!;
  let come = () => {};
  const later = new Promise<void>((resolve) => (come = resolve));
  let asked = 0;
  iam.answers['/access'] = async (params) => {
    asked += 1;
    if (params.id === 'jan') {
      await later;
    }

    return answer(params);
  };
  renderPage('/roles', Roles, '/roles');

  await waitFor(() => expect(asked).toBe(2));
  await screen.findByRole('link', { name: 'sales' });
  expect(screen.queryByText(/ (person|people)$/)).toBeNull();

  come();
  await screen.findByText('2 people');
});
