// @vitest-environment jsdom
/**
 * The accepted recovery screens in their panels. What the tab kept is asked for with `?madeUp=` until the step store
 * keeps it; the tests of the store and of the operations take the place of these.
 */
import { act, cleanup, fireEvent, screen } from '@testing-library/react';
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

/** "Try again" answers after two seconds. */
const answered = () => act(() => new Promise((resolve) => setTimeout(resolve, 2100)));
const HELD = '30000000-0000-0000-0000-000000000301';
const day = (ahead: number) => new Date(Date.now() + ahead * 86_400_000).toISOString().slice(0, 10);
/** A reservation whose room is free in any days, for the step "Change dates". */
const reservationIsThere = () =>
  replyWith((url, { method }) => {
    if (method !== 'GET') writes.push(url.pathname);
    if (url.pathname === `/api/reservations/${HELD}`) {
      return {
        body: {
          reservationId: HELD,
          hotelId: A,
          roomId: ROOM_1,
          roomName: 'A 101',
          start: day(5),
          end: day(8),
          status: 'Confirmed',
          confirmBy: null,
          proposal: null,
        },
      };
    }
    return url.pathname === '/api/availability/free-rooms'
      ? { body: { items: [{ roomId: ROOM_1, hotelId: A }], total: 1 } }
      : undefined;
  });
const panel = () => document.querySelector('[data-panel]')!.textContent!.replace(/\s/g, ' ');
const cells = () =>
  [...document.querySelectorAll<HTMLElement>('[data-panel] [role=gridcell] [role=button]')].filter(
    (cell) => cell.getAttribute('aria-disabled') !== 'true',
  );
const chooseOtherDays = async () => {
  // A calendar that loses the focus forgets the arrival, and the step is focused in an animation frame.
  await act(() => new Promise((done) => requestAnimationFrame(done)));
  const [arrival, departure] = cells().slice(-2);
  await act(async () => void fireEvent.click(arrival!));
  await act(async () => void fireEvent.click(departure!));
  await settle();
};
const openDates = async () => {
  reservationIsThere();
  const opened = await application(`/reservations/${HELD}/dates?madeUp=unknown`);
  await settle();
  return opened;
};

it('goes back to the reservation when the repeated hold is done', async () => {
  const { router } = await openDates();
  expect(screen.getByText(unknown('Hold new dates'))).toBeTruthy();
  expect(panel()).toContain('3 nights');

  await press('Try again');
  await answered();
  await settle();

  expect(router.state.location.pathname).toBe(`/reservations/${HELD}`);
  expect(screen.queryByText('New dates confirmed')).toBeNull();
  expect(writes).toEqual([]);
});

it('stays with other days that were chosen before the hold was tried again', async () => {
  const { router } = await openDates();
  await chooseOtherDays();
  expect(panel()).toContain('1 night: the room is free');

  await press('Try again');
  await answered();

  expect(router.state.location.pathname).toBe(`/reservations/${HELD}/dates`);
  expect(screen.queryByRole('button', { name: 'Try again' })).toBeNull();
  expect(panel()).toContain('1 night: the room is free');
  expect(screen.getByRole('button', { name: 'Hold new dates' }).getAttribute('aria-disabled')).toBeNull();
});

it('does not reserve the next nights while it tries again, and keeps the focus there', async () => {
  const { router } = await openDates();
  await press('Try again');

  const next = screen.getByRole('button', { name: 'Reserve the next nights' });
  act(() => next.focus());
  await press('Reserve the next nights');

  expect(next.getAttribute('aria-disabled')).toBe('true');
  expect(document.activeElement).toBe(next);
  expect(router.state.location.pathname).toBe(`/reservations/${HELD}/dates`);
});

it('names the operation of the open step for a reservation that is not there', async () => {
  replyWith((url) => (url.pathname === `/api/reservations/${HELD}` ? { status: 404, body: {} } : undefined));
  await application(`/reservations/${HELD}/dates?madeUp=unknown`);

  expect(screen.getByText('This reservation is not here')).toBeTruthy();
  expect(screen.getByText(unknown('Hold new dates'))).toBeTruthy();
});

it.each([
  [true, 'Hotel deleted: Hotel A'],
  [false, 'Name of the hotel removed: Hotel A'],
])('says about a deleted hotel what deleting it says (all hotels: %s)', async (all, message) => {
  replyWith((url) =>
    url.pathname === '/api/room-management/my-rights'
      ? {
          body: {
            rights: ['rooms.read', 'hotels.manage'].map((permission) => ({
              permission,
              allHotels: all,
              hotels: all ? [] : [A],
            })),
          },
        }
      : undefined,
  );
  await application(`/hotels/${A}?madeUp=unknown&action=other`);

  await press('Try again');
  await answered();

  expect(screen.getByText(message)).toBeTruthy();
});

it.each([
  ['/rooms/new?madeUp=unknown', 'Room name', 'Room added: Oak. It can be reserved in a moment.'],
  ['/hotels/new?madeUp=unknown', 'Name of the hotel', 'Hotel added: Grand Baltic'],
])('%s clears the draft that was sent once it is done', async (address, label, message) => {
  await application(address);

  await press('Try again');
  await answered();

  expect(screen.getByText(message)).toBeTruthy();
  expect(screen.queryByRole('button', { name: 'Try again' })).toBeNull();
  expect(field(label).value).toBe('');
});

it.each([
  [`/rooms/${ROOM_1}?madeUp=unknown`, 'Room name', 'Changes saved: Oak'],
  ['/rooms/new?madeUp=unknown', 'Room name', 'Room added: Oak. It can be reserved in a moment.'],
  [`/hotels/${A}?madeUp=unknown`, 'Name of the hotel', 'Name saved: Grand Baltic'],
  ['/hotels/new?madeUp=unknown', 'Name of the hotel', 'Hotel added: Grand Baltic'],
])('%s keeps what was typed since, and names what was sent', async (address, label, message) => {
  await application(address);
  fireEvent.change(field(label), { target: { value: 'Pine' } });

  await press('Try again');
  await answered();

  expect(screen.getByText(message)).toBeTruthy();
  expect(field(label).value).toBe('Pine');
});
it('says nothing about an earlier operation in a panel that kept none', async () => {
  await application(`/rooms/${ROOM_1}`);

  expect(screen.queryByRole('alert')).toBeNull();
  expect(field('Room name').value).toBe('A 101');
});
