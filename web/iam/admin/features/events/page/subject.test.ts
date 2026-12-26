import { expect, it } from 'vitest';

import type { AuditEntry } from '../read-model';
import { matches, subjectOf } from './subject';

const anna = '3f2a9c1e-0000-4000-8000-000000000001';
const names = {
  client: (id: string) => `client ${id}`,
  role: (id: string) => `role ${id}`,
  unnamed: 'Deleted user',
  userName: (id: string) => (id === anna ? 'Anna' : undefined),
};
const subject = (action: string, target: string | null, actor: AuditEntry['actor'] = null) =>
  subjectOf(
    {
      id: '1',
      action,
      outcome: 'succeeded',
      actor,
      target,
      reasonCode: null,
      details: null,
      recordedAt: '2026-12-24T10:00:00Z',
    },
    names,
  );

it('is the user, the application or the role that an event changed', () => {
  expect(subject('account.created', `user:${anna}`)).toMatchObject({
    name: 'Anna',
    userId: anna,
    opens: true,
  });
  expect(subject('client.deleted', 'erp')).toMatchObject({ name: 'client erp', opens: false });
  expect(subject('iam.role.created', 'sales')).toMatchObject({ name: 'role sales', opens: false });
});

it('does not open a user who is gone', () => {
  expect(subject('account.deleted', 'user:gone')).toMatchObject({ name: 'Deleted user', opens: false });
});

it('is the one who tried when a failed change has no target', () => {
  expect(subject('operation.failed', null, { kind: 'user', id: anna })).toMatchObject({ name: 'Anna' });
});

it('is found by a part of the name and by the visible start of the id', () => {
  const found = subject('account.created', `user:${anna}`);

  expect(matches(found, '')).toBe(true);
  expect(matches(found, ' NN')).toBe(true);
  expect(matches(found, '3f2a9c1e')).toBe(true);
  expect(matches(found, '3f2a')).toBe(false);
});
