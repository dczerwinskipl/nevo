import { expect, it } from 'vitest';

import type { User } from '../../users/read-model';
import type { Assignment } from './api';
import { holdersOf } from './holders';

const user = (id: string) => ({ id, name: id }) as User;
const assignment = (assignmentId: string, roleId: string, company: string): Assignment => ({
  assignmentId,
  roleId,
  scope: { dimensions: { company: { values: [company], unrestricted: false } } },
  restrictions: {},
});

it('has a user once, with everything that gives the role', () => {
  const access = new Map([
    ['anna', { assignments: [assignment('1', 'sales', 'North'), assignment('2', 'sales', 'South')] }],
    ['jan', { assignments: [assignment('3', 'accounting', 'North')] }],
  ]);
  const holders = holdersOf('sales', [user('anna'), user('jan'), user('unknown')], access);

  expect(holders).toHaveLength(1);
  expect(holders[0]).toMatchObject({
    user: { id: 'anna' },
    scope: { dimensions: { company: { values: ['North', 'South'] } } },
  });
  expect(holders[0]!.sources.map(({ assignmentId }) => assignmentId)).toEqual(['1', '2']);
});
