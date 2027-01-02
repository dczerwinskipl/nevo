// @vitest-environment jsdom
/** The helpers of the tests of the whole application: a test whose time is over does not touch the next one. */
import { act, cleanup } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, vi } from 'vitest';

import { it, open, settle, wideWindow } from '../test-support/application';
import { createBookingRouter } from './router';

vi.mock('../shared/session', () => ({
  currentToken: () => 'token',
  currentUserName: () => 'anna',
  signIn: vi.fn(),
  signOut: vi.fn(),
  signOutEverywhere: vi.fn(),
}));

beforeEach(() => {
  localStorage.clear();
  wideWindow();
});
afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

describe('a test whose time is over', () => {
  const seesRooms = () => vi.waitFor(() => expect(document.body.textContent).toContain('A 101'), { timeout: 3000 });

  // The three go together, in this order. The first runs out of time inside `act`, as on a busy computer.
  it.fails(
    'is reported as failed',
    async () => {
      await open('/rooms', createBookingRouter);
      // One long `act`, over the limit: it ends while the next test is inside an `act` of its own.
      await act(() => new Promise((done) => setTimeout(done, 2000)));
    },
    1000,
  );

  it('does not disturb the test that follows', async () => {
    await open('/rooms', createBookingRouter);
    // Long enough for the former function to end here, if it were still running.
    for (let moment = 0; moment < 10; moment += 1) {
      await settle();
    }

    await seesRooms();
    // Above the usual limit: it may also wait for the former function, with 1.5 seconds of moments of its own.
  }, 15_000);

  it('leaves the later ones able to draw', async () => {
    await open('/rooms', createBookingRouter);

    await seesRooms();
  });
});
