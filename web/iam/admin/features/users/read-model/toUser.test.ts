import { expect, it } from 'vitest';

import type { AuditEntry } from '../../events/read-model';
import { toUser } from './toUser';

const account = {
  accountId: 'a',
  userName: 'anna',
  email: 'anna@example.com',
  isDeactivated: false,
  isLockedOut: false,
  mfaEnabled: false,
};

/** Given oldest first, one for each hour; the log is newest first. */
const user = (...actions: string[]) =>
  toUser(
    account,
    actions
      .map((action, hour) => ({ action, recordedAt: `2026-12-24T0${hour}:00:00Z` }) as AuditEntry)
      .reverse(),
  );

it('is invited until the first password, also after the invitation was sent again', () => {
  expect(user('account.created').status).toBe('invited');
  expect(user('account.created', 'account.password-reset-initiated')).toMatchObject({
    status: 'invited',
    linkSentAt: '2026-12-24T01:00:00Z',
  });
  expect(user('account.created', 'password.reset').status).toBe('active');
});

it('has no password between a reset by an administrator and a new password', () => {
  const reset = [
    'account.created',
    'password.reset',
    'authentication.succeeded',
    'account.password-reset-initiated',
  ];

  expect(user(...reset)).toMatchObject({ status: 'reset', passwordSetAt: undefined });
  expect(user(...reset, 'password.reset')).toMatchObject({
    status: 'active',
    passwordSetAt: '2026-12-24T04:00:00Z',
  });
});

it('keeps the password when only a link was asked for', () => {
  expect(user('account.created', 'password.reset', 'password.reset-requested')).toMatchObject({
    status: 'active',
    passwordSetAt: '2026-12-24T01:00:00Z',
  });
});
