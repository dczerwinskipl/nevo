import { expect, it } from 'vitest';

import type { Status, User } from '../read-model';
import { filterUsers, noFilters, withStatus } from './filters';

const user = (name: string, status: Status, mfa = false): User => ({
  id: name,
  name,
  email: `${name}@nordwind.example`,
  mfa,
  status,
  events: [],
});
const users = [user('anna.nowak', 'active', true), user('Jan', 'locked'), user('ewa', 'invited')];
const names = (found: User[]) => found.map(({ name }) => name);

it('finds a user by a part of the name or of the e-mail, whatever the case', () => {
  expect(names(filterUsers(users, { ...noFilters, query: ' NOWAK ' }))).toEqual(['anna.nowak']);
  expect(names(filterUsers(users, { ...noFilters, query: 'jan@nord' }))).toEqual(['Jan']);
});

it('needs both the text and the status', () => {
  expect(filterUsers(users, { query: 'anna', status: 'locked' })).toEqual([]);
});

it('counts an invited user as one without a password, not as one without MFA', () => {
  expect(names(withStatus(users, 'noMfa'))).toEqual(['Jan']);
  expect(names(withStatus(users, 'invited'))).toEqual(['ewa']);
});
