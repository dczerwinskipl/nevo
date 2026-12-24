import { expect, it } from 'vitest';

import type { AuditEntry } from '../read-model';
import { initialFilters } from './filters';
import { happeningsOf } from './happenings';

const now = Date.parse('2026-12-24T12:00:00Z');
const names = {
  client: (id: string) => id,
  role: (id: string) => id,
  unnamed: 'Deleted user',
  userName: (id: string) => ({ anna: 'Anna', jan: 'Jan' })[id],
};
const event = (action: string, userId: string, minutesAgo: number): AuditEntry => ({
  id: `${action} ${userId} ${minutesAgo}`,
  action,
  outcome: 'succeeded',
  actor: null,
  target: `user:${userId}`,
  reasonCode: null,
  details: null,
  recordedAt: new Date(now - minutesAgo * 60_000).toISOString(),
});
const newestFirst = [
  event('authentication.failed', 'anna', 1),
  event('mfa.enrollment-started', 'anna', 2),
  event('authentication.failed', 'anna', 3),
  event('account.created', 'jan', 4),
  event('authentication.failed', 'anna', 20 * 24 * 60),
];
const rows = (filters: Partial<typeof initialFilters>, user?: string) =>
  happeningsOf(newestFirst, { ...initialFilters, ...filters }, { about: () => [], names, now, user }).map(
    ({ count, entry, subject }) => [entry.action, subject.name, count],
  );

it('leaves out the steps inside another event, so the same thing around them is one row', () => {
  expect(rows({})).toEqual([
    ['authentication.failed', 'Anna', 2],
    ['account.created', 'Jan', 1],
  ]);
});

it('looks for a name in the rows', () => {
  expect(rows({ query: 'jan' })).toEqual([['account.created', 'Jan', 1]]);
});

it('has only what the filters let through', () => {
  expect(rows({ kind: 'accounts' })).toEqual([['account.created', 'Jan', 1]]);
  expect(rows({ period: 'month' }, 'anna')).toEqual([
    ['authentication.failed', 'Anna', 2],
    ['authentication.failed', 'Anna', 1],
  ]);
});
