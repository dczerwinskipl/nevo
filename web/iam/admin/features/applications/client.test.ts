import { expect, it, vi } from 'vitest';

import { isConsole } from './client';

vi.mock('../../shared/config', () => ({
  currentConfig: () => ({ authority: 'https://iam.example', clientId: 'company-console' }),
}));

it('knows the console by the id it signs in with, so it can never delete itself', () => {
  expect(isConsole({ clientId: 'company-console' })).toBe(true);
  expect(isConsole({ clientId: 'iam-admin' })).toBe(false);
});
