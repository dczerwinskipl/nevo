import { expect, it } from 'vitest';

import type { AuditEntry } from '../read-model';
import { groupEvents } from './grouping';

/** An event of `target` at a time of one day. The console reads the log newest first. */
const event = (action: string, time: string, target = 'alice', details = {}): AuditEntry => ({
  id: `${action} ${time}`,
  action,
  outcome: 'succeeded',
  actor: null,
  target,
  reasonCode: null,
  details,
  recordedAt: `2026-12-24T${time}:00Z`,
});
const group = (...entries: AuditEntry[]) =>
  groupEvents(entries, ({ details }) => Object.values(details ?? {})).map(({ entry, count, since }) => ({
    action: entry.action,
    at: entry.recordedAt.slice(11, 16),
    count,
    since: since.slice(11, 16),
  }));

it('puts the same event within an hour in one row, with the time of the first one', () => {
  expect(
    group(
      event('authentication.succeeded', '10:40'),
      event('authentication.succeeded', '10:20'),
      event('authentication.succeeded', '10:05'),
    ),
  ).toEqual([{ action: 'authentication.succeeded', at: '10:40', count: 3, since: '10:05' }]);
});

it('starts a new row after an hour', () => {
  expect(
    group(event('authentication.succeeded', '12:00'), event('authentication.succeeded', '10:59')),
  ).toHaveLength(2);
});

it('keeps users and the subjects of a change apart', () => {
  expect(
    group(
      event('iam.role-assigned', '10:03', 'alice', { role: 'sales' }),
      event('iam.role-assigned', '10:02', 'alice', { role: 'accounting' }),
      event('iam.role-assigned', '10:01', 'bob', { role: 'accounting' }),
    ),
  ).toHaveLength(3);
});

it('counts the failed attempts in the row of the lock they caused', () => {
  expect(
    group(
      event('account.locked-out', '10:05'),
      event('authentication.failed', '10:04'),
      event('authentication.failed', '10:03'),
    ),
  ).toEqual([{ action: 'account.locked-out', at: '10:05', count: 2, since: '10:03' }]);
});

it('does the same when the last attempt is recorded after the lock', () => {
  expect(
    group(
      event('authentication.failed', '10:06'),
      event('account.locked-out', '10:05'),
      event('authentication.failed', '10:04'),
    ),
  ).toEqual([{ action: 'account.locked-out', at: '10:06', count: 2, since: '10:04' }]);
});

it('leaves a lock without attempts and another lock as rows of their own', () => {
  expect(group(event('account.locked-out', '10:30'), event('account.locked-out', '10:05'))).toHaveLength(2);
});
