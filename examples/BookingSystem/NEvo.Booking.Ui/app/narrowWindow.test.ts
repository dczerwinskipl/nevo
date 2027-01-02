// @vitest-environment jsdom
/** A panel stands beside the list from 730 px; below that the window is a phone. */
import { cleanup, fireEvent, screen } from '@testing-library/react';
import { afterEach, beforeEach, expect, vi } from 'vitest';

import { A, it, open, replyWith, ROOM_1, settle, wideWindow } from '../test-support/application';
import { createBookingRouter } from './router';

vi.mock('../shared/session', () => ({
  currentToken: () => 'token',
  currentUserName: () => 'maria',
  signIn: vi.fn(),
  signOut: vi.fn(),
  signOutEverywhere: vi.fn(),
}));

const ID = '30000000-0000-0000-0000-000000000001';
const reservation = {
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

function windowOf(width: number) {
  wideWindow(width);
  Element.prototype.scrollIntoView = () => {};
  replyWith((url) => {
    if (url.pathname === '/api/reservations/find') {
      return { body: { items: [reservation], total: 1 } };
    }

    return url.pathname === `/api/reservations/${ID}` ? { body: reservation } : undefined;
  });
}

beforeEach(() => localStorage.clear());
afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const application = (address: string) => open(address, createBookingRouter);
const row = () => document.querySelector(`[data-focus-key="${ID}"]`)!;
/** The list as it is: its filters, the name of a tab and the arrow at the end of a row. */
const list = () => ({
  sheet: screen.queryByRole('button', { name: 'Filters', hidden: true }) !== null,
  past: [...document.querySelectorAll('[role=tab]')].map((tab) => tab.textContent).at(-1),
  arrow: row().querySelector('svg.lucide-chevron-right') !== null,
});
const bar = () => screen.getByRole('button', { name: 'Cancel reservation' }).closest('.fixed');

const WIDE = { sheet: false, past: 'Past and cancelled', arrow: false };
const PHONE = { sheet: true, past: 'Past', arrow: true };

it.each([
  [780, WIDE],
  [730, WIDE],
  [729, PHONE],
  [700, PHONE],
])('has at %i px the list in one form, also when a panel opens', async (width, form) => {
  windowOf(width);
  await application('/reservations');
  // The rows are there when the list has answered, which under load takes longer than the moment `open` waits.
  await vi.waitFor(() => expect(row()).not.toBeNull(), { timeout: 3000 });
  expect(list()).toEqual(form);

  fireEvent.click(row().querySelector('button')!, { detail: 1 });
  await settle();

  expect(list()).toEqual(form);
});

it.each([
  [780, false],
  [700, true],
])('has at %i px the bar of actions fixed to the window only on a phone', async (width, fixed) => {
  windowOf(width);
  await application(`/reservations/${ID}`);

  expect(bar() !== null).toBe(fixed);
});

it.each([
  [780, 0],
  [700, 1],
])('has at %i px an arrow at a row of rooms only on a phone', async (width, arrows) => {
  windowOf(width);
  await application('/rooms');

  const item = screen.getByRole('button', { name: 'A 101' }).closest('[data-focus-key]')!;
  expect(item.querySelectorAll('svg.lucide-chevron-right')).toHaveLength(arrows);
});
