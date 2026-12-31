// @vitest-environment jsdom
/**
 * The accepted recovery screens in their panels. What the tab kept is asked for with `?madeUp=` until the step store
 * keeps it; the tests of the store and of the operations take the place of these.
 */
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

let writes: string[];

beforeEach(() => {
  localStorage.clear();
  wideWindow();
  writes = [];
  replyWith((url, { method }) => {
    if (method !== 'GET') writes.push(url.pathname);
    // "Add hotel" needs the right for all hotels.
    return url.pathname === '/api/room-management/my-rights'
      ? {
          body: {
            rights: ['rooms.read', 'rooms.manage', 'hotels.manage'].map((permission) => ({
              permission,
              allHotels: true,
              hotels: [],
            })),
          },
        }
      : undefined;
  });
});
afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const application = (address: string) => open(address, createBookingRouter);
const press = async (name: string) => {
  fireEvent.click(screen.getByRole('button', { name }), { detail: 1 });
  await settle();
};
const field = (name: string) => screen.getByRole<HTMLInputElement>('textbox', { name });
const unknown = (action: string) => `We do not know whether “${action}” was done`;

it.each([
  [`/rooms/${ROOM_1}?madeUp=unknown`, 'Room name', 'Oak'],
  ['/rooms/new?madeUp=unknown', 'Room name', 'Oak'],
  [`/hotels/${A}?madeUp=unknown`, 'Name of the hotel', 'Grand Baltic'],
  ['/hotels/new?madeUp=unknown', 'Name of the hotel', 'Grand Baltic'],
])('%s keeps what was typed, and Enter saves nothing while it tries again', async (address, label, typed) => {
  await application(address);
  expect(field(label).value).toBe(typed);
  expect(writes).toEqual([]);

  await press('Try again');
  fireEvent.submit(field(label).closest('form')!);
  await settle();

  expect(screen.getByRole('button', { name: 'Trying again' })).toBeTruthy();
  expect(field(label).readOnly).toBe(true);
  expect(writes).toEqual([]);
});

it('names the second action of a panel', async () => {
  await application(`/rooms/${ROOM_1}?madeUp=unknown&action=other`);

  expect(screen.getByText(unknown('Take out of use'))).toBeTruthy();
  expect(field('Room name').value).toBe('A 101');
});

it.each([
  [`/rooms/${ROOM_1}?madeUp=draft-no-right`, ['Oak', '4'], 'A 101'],
  [`/hotels/${A}?madeUp=draft-no-right`, ['Grand Baltic'], 'Hotel A'],
])('%s shows only what was typed once it may not be read', async (address, typed, read) => {
  await application(address);
  const panel = document.querySelector('[data-panel]')!;

  expect(screen.getByRole('alert').textContent).toContain('You no longer have access to this');
  expect([...panel.querySelectorAll('dd')].map((one) => one.textContent)).toEqual(typed);
  expect(panel.textContent).not.toContain(read);
  expect(panel.querySelector('input, button')).toBeNull();
});

it('says that a reservation is held when it cannot be read after a reload', async () => {
  await application('/reservations/30000000-0000-0000-0000-000000000301?madeUp=held-unread');

  expect(screen.getByRole('alert').textContent).toContain('The room is held');
  expect(screen.getByRole('alert').textContent).toContain('The reservation is waiting for confirmation');
});

it('says nothing about an earlier operation in a panel that kept none', async () => {
  await application(`/rooms/${ROOM_1}`);

  expect(screen.queryByRole('alert')).toBeNull();
  expect(field('Room name').value).toBe('A 101');
});
