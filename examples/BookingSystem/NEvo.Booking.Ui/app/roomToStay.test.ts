// @vitest-environment jsdom
/** From the panel of a room to the reservation of a stay: another place, without a reload, with one panel. */
import { cleanup, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, expect, vi } from 'vitest';

import { A, it, open, replyWith, ROOM_1, settle, wideWindow } from '../test-support/application';
import { createBookingRouter } from './router';

vi.mock('../shared/session', () => ({
  currentToken: () => 'token',
  currentUserName: () => 'anna',
  signIn: vi.fn(),
  signOut: vi.fn(),
  signOutEverywhere: vi.fn(),
}));

const STAY = '30000000-0000-0000-0000-000000000301';
const day = (ahead: number) => new Date(Date.now() + ahead * 86_400_000).toISOString().slice(0, 10);
const stay = () => ({
  reservationId: STAY,
  hotelId: A,
  roomId: ROOM_1,
  roomName: 'A 101',
  start: day(0),
  end: day(2),
  status: 'Confirmed',
  confirmBy: null,
  proposal: null,
  version: '00000000000000000000000000000001',
});

beforeEach(() => {
  localStorage.clear();
  Element.prototype.scrollIntoView = () => {};
});
afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const panels = () => document.querySelectorAll('[data-workspace-surface="secondary"]:not([inert])');

it.each([
  ['a wide window', 1440],
  ['a phone', 375],
])('opens the reservation of a stay in %s, and the panel takes the focus', async (_, width) => {
  wideWindow(width);
  replyWith((url) => {
    if (url.pathname === '/api/reservations/find') {
      return { body: { items: [stay()], total: 1 } };
    }
    return url.pathname === `/api/reservations/${STAY}` ? { body: stay() } : undefined;
  });
  const { router } = await open(`/rooms/${ROOM_1}`, createBookingRouter);

  const stayButton = await within(document.querySelector<HTMLElement>('[data-panel]')!).findByRole(
    'button',
    { name: /2 nights/ },
    { timeout: 3000 },
  );
  fireEvent.click(stayButton, { detail: 1 });
  await settle();

  await vi.waitFor(
    () => {
      expect(router.state.location.pathname).toBe(`/reservations/${STAY}`);
      expect(panels()).toHaveLength(1);
      expect(screen.queryByLabelText('Room name')).toBeNull();
      expect(screen.getByRole('button', { name: 'Cancel reservation' })).toBeTruthy();
      expect([document.activeElement?.tagName, document.activeElement?.textContent]).toEqual(['H2', 'Reservation']);
    },
    { timeout: 3000 },
  );
});
