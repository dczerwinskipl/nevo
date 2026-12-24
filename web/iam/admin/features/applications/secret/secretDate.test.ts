import { expect, it } from 'vitest';

import { secretDateOf } from './secretDate';

const event = (action: string, target: string, recordedAt: string) => ({ action, recordedAt, target });
const newestFirst = [
  event('client.redirects-changed', 'erp', '5'),
  event('client.secret-rotated', 'reports', '4'),
  event('client.secret-rotated', 'erp', '3'),
  event('client.registered', 'erp', '1'),
];

it('is when the secret was made last', () => {
  expect(secretDateOf('erp', newestFirst)).toBe('3');
  expect(secretDateOf('unknown', newestFirst)).toBeUndefined();
});
