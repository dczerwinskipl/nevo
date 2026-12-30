// @vitest-environment jsdom
/** The address and the panel, on the pages of the application. */
import { cleanup, fireEvent, screen } from '@testing-library/react';
import { afterEach, beforeEach, expect, vi } from 'vitest';

import { A, it, open, ROOM_1, ROOM_2, ROOM_OF_B, settle, wideWindow } from '../test-support/application';
import { createBookingRouter } from './router';

vi.mock('../shared/session', () => ({
  currentToken: () => 'token',
  currentUserName: () => 'maria',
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

const application = (address: string) => open(address, createBookingRouter);
// The heading of the panel: the calendar of a stay has a hidden one of its own.
const heading = () =>
  document.querySelector('[data-workspace-surface="secondary"]:not([inert]) h2[data-workspace-header-title]')?.textContent ?? null;
const press = async (name: string) => {
  fireEvent.click(screen.getByRole('button', { name }), { detail: 1 });
  await settle();
};
const at = () => window.location.pathname;
const history = async (way: 'back' | 'forward') => {
  window.history[way]();
  await settle();
};
const go = async (router: ReturnType<typeof createBookingRouter>, to: string, replace = false) => {
  await router.navigate({ to, replace } as never);
  await settle();
};

it('opens the panel of a row, changes it with another row, and closes it with the cross', async () => {
  await application('/rooms?tab=kept');
  const row = await screen.findByRole('button', { name: 'A 101' });
  row.focus();

  await press('A 101');
  expect([at(), heading()]).toEqual([`/rooms/${ROOM_1}`, 'A 101']);
  expect(window.location.search).toContain('tab=kept');
  expect(screen.getByRole('button', { name: 'A 101' }).getAttribute('aria-current')).toBe('true');
  expect(document.activeElement?.textContent).toBe('A 101');

  await press('A 102');
  expect([at(), heading()]).toEqual([`/rooms/${ROOM_2}`, 'A 102']);

  await press('Close');
  expect([at(), heading()]).toEqual(['/rooms', null]);
  expect(window.location.search).toContain('tab=kept');
  // The list was never built again.
  expect(screen.getByRole('button', { name: 'A 101' })).toBe(row);
});

it('closes the panel with the arrow of its first step, and gives the focus back to the row', async () => {
  await application('/rooms');
  screen.getByRole('button', { name: 'A 101' }).focus();
  await press('A 101');

  await press('Back: Rooms');

  expect([at(), heading()]).toEqual(['/rooms', null]);
  expect(document.activeElement?.textContent).toBe('A 101');
});

it('gives the focus to the row of a panel that was opened by its address', async () => {
  await application(`/rooms/${ROOM_2}`);
  expect(heading()).toBe('A 102');

  await press('Close');
  await settle();

  expect(document.activeElement?.textContent).toBe('A 102');
});

it('follows back and forward of the browser', async () => {
  await application('/rooms');
  await press('A 101');
  await press('A 102');

  await history('back');
  expect([at(), heading()]).toEqual([`/rooms/${ROOM_1}`, 'A 101']);
  await history('back');
  expect([at(), heading()]).toEqual(['/rooms', null]);
  await history('forward');
  expect([at(), heading()]).toEqual([`/rooms/${ROOM_1}`, 'A 101']);
});

it('goes to the next step with the address, and back one step or away', async () => {
  const { router } = await application('/reservations');
  await go(router, '/reservations/abc');
  expect(heading()).toBe('Reservation');

  await go(router, '/reservations/abc/dates');
  expect(heading()).toBe('Change dates');

  await press('Back: Reservation');
  expect([at(), heading()]).toEqual(['/reservations/abc', 'Reservation']);

  await go(router, '/reservations/abc/dates');
  await history('back');
  expect([at(), heading()]).toEqual(['/reservations/abc', 'Reservation']);
  await history('forward');
  expect([at(), heading()]).toEqual(['/reservations/abc/dates', 'Change dates']);

  await press('Close');
  expect([at(), heading()]).toEqual(['/reservations', null]);
});

it.each([
  ['/reservations/abc', 'Reservation'],
  ['/reservations/abc/dates', 'Change dates'],
  ['/reservations/new', 'New reservation'],
  [`/reservations/new/summary?stayRoom=${ROOM_1}`, 'Summary'],
  ['/rooms/new', 'New room'],
  [`/hotels/${A}`, 'Hotel A'],
])('opens %s directly', async (address, title) => {
  await application(address);

  expect(heading()).toBe(title);
  expect(at()).toBe(address.split('?')[0]);
});

it('goes back from a step that was opened directly to the first one', async () => {
  await application(`/reservations/new/summary?stayRoom=${ROOM_1}&people=3`);

  await press('Back: New reservation');
  await settle();

  expect([at(), heading()]).toEqual(['/reservations/new', 'New reservation']);
  // No button opened this step: the heading takes the focus.
  expect(document.activeElement?.textContent).toBe('New reservation');
  expect(window.location.search).toContain('people=3');
});

it('drops the parameters of a new reservation when its panel is closed', async () => {
  await application(`/reservations/new/summary?stayRoom=${ROOM_1}&people=3&view=kept`);

  await press('Close');

  expect(at()).toBe('/reservations');
  expect(window.location.search).toBe('?view=kept');
});

it('goes from one panel to another, also in place of the address it leaves', async () => {
  const { router } = await application('/reservations');
  // The heading has it, and so has the empty list.
  fireEvent.click(screen.getAllByRole('button', { name: 'Add reservation' })[0]!, { detail: 1 });
  await settle();
  await go(router, `/reservations/new/summary?stayRoom=${ROOM_1}`);
  expect(heading()).toBe('Summary');

  // After "Reserve room": the reservation in place of the summary.
  await go(router, '/reservations/abc', true);
  expect(heading()).toBe('Reservation');
  await history('back');
  expect([at(), heading()]).toEqual(['/reservations/new', 'New reservation']);

  // "Reserve the next nights".
  await go(router, '/reservations/abc/dates');
  await go(router, '/reservations/new');
  expect(heading()).toBe('New reservation');
});

it('says that a room of another hotel is not here, and keeps the hotel', async () => {
  await application(`/rooms/${ROOM_OF_B}`);

  expect(screen.getByText('This room is not here')).toBeTruthy();
  expect(localStorage.getItem('nevo-booking.hotel')).toBeNull();

  await press('Back to rooms');
  expect([at(), heading()]).toEqual(['/rooms', null]);
});

it('takes the panel with it when another place is opened', async () => {
  await application(`/rooms/${ROOM_1}`);

  fireEvent.click(screen.getByRole('link', { name: /Hotels/ }), { detail: 1 });
  await settle();

  expect([at(), heading()]).toEqual(['/hotels', null]);
  expect(screen.getByRole('button', { name: 'Hotel B' })).toBeTruthy();
});
