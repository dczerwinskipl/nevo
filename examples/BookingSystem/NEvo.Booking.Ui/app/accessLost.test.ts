// @vitest-environment jsdom
/** E1, V4, R21: after the right to rooms is taken away nothing of a room stays, and nothing is read in a loop. */
import { focusManager } from '@tanstack/react-query';
import { act, cleanup, screen } from '@testing-library/react';
import { afterEach, beforeEach, expect, vi } from 'vitest';

import { A, it, open, replyWith, ROOM_1, settle, wideWindow } from '../test-support/application';
import { createBookingRouter } from './router';

vi.mock('../shared/session', async (original) => ({
  ...(await original<typeof import('../shared/session')>()),
  currentToken: () => 'token',
  currentUserName: () => 'anna',
  signIn: vi.fn(),
  signOut: vi.fn(),
}));

const ID = 'e0000000-0000-0000-0000-000000000001';

const reservation = {
  version: '12345678901234567890123456789012',
  reservationId: ID,
  hotelId: A,
  roomId: ROOM_1,
  roomName: 'A 101',
  start: '2099-01-05',
  end: '2099-01-08',
  status: 'Confirmed',
  confirmBy: null,
  proposal: null,
};

let roomsRefused: boolean;
let roomReadings: number;

beforeEach(() => {
  localStorage.clear();
  wideWindow();
  Element.prototype.scrollIntoView = () => {};
  roomsRefused = false;
  roomReadings = 0;
  replyWith((url) => {
    if (url.pathname === '/api/room-management/rooms') {
      roomReadings += 1;
      // One room that is out of use: what Reservations says "there is no room" for.
      return roomsRefused
        ? { status: 403, body: {} }
        : {
            body: {
              items: [{ roomId: ROOM_1, hotelId: A, name: 'A 101', capacity: 4, status: 'Inactive', version: '1' }],
              total: 1,
            },
          };
    }
    if (url.pathname === `/api/reservations/${ID}`) return { body: reservation };
    if (url.pathname === '/api/reservations/find') return { body: { items: [], total: 0 } };
    return undefined;
  });
});
afterEach(() => {
  cleanup();
  focusManager.setFocused(undefined);
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const comeBack = async () => {
  await act(async () => {
    focusManager.setFocused(false);
    focusManager.setFocused(true);
  });
  await settle();
  await settle();
};

it('drops the capacity and "out of use" from a reservation', async () => {
  await open(`/reservations/${ID}`, createBookingRouter);
  // The rooms are read after the reservation, which can take longer under a full run.
  await vi.waitFor(() => expect(screen.getByText('for 4 people')).toBeTruthy(), { timeout: 3000 });

  roomsRefused = true;
  await comeBack();

  expect(screen.queryByText('for 4 people')).toBeNull();
  expect(screen.queryByText(/out of use/i)).toBeNull();
});

it('does not say from cached rooms that there is no room, and does not read again and again', async () => {
  await open('/reservations', createBookingRouter);
  const add = () => screen.getAllByRole('button', { name: 'Add reservation' })[0]!;
  expect(add().hasAttribute('disabled') || add().getAttribute('aria-disabled') === 'true').toBe(true);

  roomsRefused = true;
  await comeBack();

  expect(add().hasAttribute('disabled') || add().getAttribute('aria-disabled') === 'true').toBe(false);
  const read = roomReadings;
  await settle();
  await settle();
  expect(roomReadings).toBe(read);
});
