// @vitest-environment jsdom
import { beforeEach, expect, it, vi } from 'vitest';

import { changeMadeUp, madeUpReservations } from '../made-up';
import { start } from './start';

vi.mock('../shared/config', () => ({ loadConfig: vi.fn() }));
vi.mock('../shared/session', () => ({
  currentUserName: () => '',
  ensureSession: vi.fn(),
  isSignedOut: () => false,
  signIn: vi.fn(),
}));

const address = () => location.pathname + location.search;
const status = async () => (await madeUpReservations())[0]!.status;

beforeEach(() => localStorage.clear());

it.each(['reset', 'normal', 'long-names'])('takes ?state=%s out of the address once it is applied', async (state) => {
  history.replaceState(null, '', `/reservations?view=waiting&state=${state}`);

  await start();

  expect(address()).toBe('/reservations?view=waiting');
});

it('keeps what was changed after the page that was reset is loaded again', async () => {
  history.replaceState(null, '', '/reservations?state=reset');
  await start();
  changeMadeUp(({ reservations }) => (reservations[0]!.status = 'Cancelled'));

  await start();

  expect(await status()).toBe('Cancelled');
});

it('leaves the state of a sign-in answer where it is', async () => {
  history.replaceState(null, '', '/callback?code=1&state=abc');

  await start();

  expect(address()).toBe('/callback?code=1&state=abc');
});
