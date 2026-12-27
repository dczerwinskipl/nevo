// @vitest-environment jsdom
import { beforeEach, expect, it, vi } from 'vitest';

import { start } from './start';

vi.mock('../shared/config', () => ({ loadConfig: vi.fn() }));
vi.mock('../shared/session', () => ({
  ensureSession: vi.fn(),
  isSignedOut: () => false,
  signIn: vi.fn(),
}));

const address = () => location.pathname + location.search;

beforeEach(() => localStorage.clear());

it.each(['normal', 'long-names'])('takes ?state=%s out of the address once it is applied', async (state) => {
  history.replaceState(null, '', `/reservations?view=waiting&state=${state}`);

  await start();

  expect(address()).toBe('/reservations?view=waiting');
});

it('leaves the state of a sign-in answer where it is', async () => {
  history.replaceState(null, '', '/callback?code=1&state=abc');

  await start();

  expect(address()).toBe('/callback?code=1&state=abc');
});
