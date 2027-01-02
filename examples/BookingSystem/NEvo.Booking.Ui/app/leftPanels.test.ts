// @vitest-environment jsdom
/**
 * A jump of a phone from a panel straight to another place. Nevo UI draws the panel that was left once more, in the page
 * of that place, so nothing in it may need what only its own page provides.
 */
import { act, cleanup, fireEvent, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, vi } from 'vitest';

import { A, it, open, replyWith, ROOM_1, ROOM_2, settle, toldFailures, wideWindow, type Reply } from '../test-support/application';
import { createBookingRouter } from './router';

vi.mock('../shared/session', () => ({
  currentToken: () => 'token',
  currentUserName: () => 'maria',
  signIn: vi.fn(),
  signOut: vi.fn(),
  signOutEverywhere: vi.fn(),
}));

const ID = 'e0000000-0000-0000-0000-000000000001';
const DAYS = 'arrival=2099-01-05&departure=2099-01-08&people=2';
const SUMMARY = `/reservations/new/summary?${DAYS}&stayRoom=${ROOM_2}`;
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

/** The writes wait until the test answers them. */
let waiting: ((status: number) => void)[];

beforeEach(() => {
  localStorage.clear();
  wideWindow(375);
  Element.prototype.scrollIntoView = () => {};
  waiting = [];
  replyWith((url, { method }) => {
    if (url.pathname === '/api/room-management/my-rights') {
      // With the right for all hotels, so that 'Add hotel' can be opened.
      const rights = ['rooms.read', 'rooms.manage', 'hotels.manage'];

      return { body: { rights: rights.map((permission) => ({ permission, allHotels: true, hotels: [] })) } };
    }
    if (method === 'POST') {
      return new Promise<Extract<Reply, { body: unknown }>>((done) =>
        waiting.push((status) => done({ status, body: {} })),
      );
    }
    if (url.pathname.endsWith('/free-rooms')) {
      return { body: { items: [{ roomId: ROOM_2, hotelId: A }] } };
    }

    return url.pathname === `/api/reservations/${ID}` ? { body: reservation } : undefined;
  });
});
afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const panel = () => document.querySelector<HTMLElement>('[data-workspace-surface="secondary"]:not([inert])')!;
const jump = async (router: ReturnType<typeof createBookingRouter>, to: string) => {
  await act(async () => router.history.push(to));
  await settle();
};
/** An answer can take longer than a pause on a busy computer, and a button is not there or disabled until then. */
const press = async (button: () => HTMLElement, clientY: number) => {
  await vi.waitFor(() => expect(button()).toHaveProperty('disabled', false), { timeout: 3000 });
  fireEvent.click(button(), { detail: 1, clientY });
  await settle();
};
const reserve = () => press(() => screen.getByRole('button', { name: 'Reserve room' }), 700);
const answer = async (status: number) => {
  await act(async () => waiting.at(-1)!(status));
  await settle();
};
const standsOn = (title: string) => {
  expect(screen.queryByText('Something went wrong')).toBeNull();
  expect(screen.getByRole('heading', { level: 1, name: title })).toBeTruthy();
};
const PLACES = [
  ['/rooms', 'Rooms'],
  ['/hotels', 'Hotels'],
] as const;
const FAILED = /^Could not reserve room A 102/;

describe.each(PLACES)('a jump of a phone from the summary to %s', (place, title) => {
  it('shows that place, and no action of the summary', async () => {
    const { router } = await open(SUMMARY, createBookingRouter);
    expect(screen.getByRole('button', { name: 'Reserve room' })).toBeTruthy();

    await jump(router, place);

    standsOn(title);
    expect(screen.queryByRole('button', { name: 'Reserve room' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Choose another room' })).toBeNull();
  });

  it('shows the short message when the room is reserved afterwards', async () => {
    const { router } = await open(SUMMARY, createBookingRouter);
    await reserve();

    await jump(router, place);
    standsOn(title);
    await answer(200);

    standsOn(title);
    expect(screen.getByText('The room is waiting for a confirmation')).toBeTruthy();
    expect(toldFailures()).toEqual([]);
  });

  it('tells above the list that the room could not be reserved', async () => {
    const { router } = await open(SUMMARY, createBookingRouter);
    await reserve();

    await jump(router, place);
    await answer(500);

    standsOn(title);
    expect(toldFailures()).toHaveLength(1);
    expect(toldFailures()[0]).toMatch(FAILED);
  });

  it('keeps a failure that was told before', async () => {
    const { router } = await open(SUMMARY, createBookingRouter);
    await reserve();
    await jump(router, '/reservations');
    await answer(500);
    // To the summary again, as a user goes there.
    await press(() => screen.getAllByRole('button', { name: 'Add reservation' })[0]!, 100);
    await press(() => screen.getByRole('button', { name: /^A 102/ }), 300);
    await vi.waitFor(() => expect(screen.getByRole('button', { name: 'Reserve room' })).toBeTruthy(), { timeout: 3000 });

    await jump(router, place);

    standsOn(title);
    expect(toldFailures()).toHaveLength(1);
    expect(toldFailures()[0]).toMatch(FAILED);
  });

  it('also comes by way of the list of reservations', async () => {
    const { router } = await open(SUMMARY, createBookingRouter);

    await act(async () => {
      router.history.push('/reservations');
      router.history.push(place);
    });
    await settle();

    standsOn(title);
  });
});

describe.each([
  ['the choice of a room', `/reservations/new?${DAYS}`],
  ['a reservation', `/reservations/${ID}`],
  ['the change of dates', `/reservations/${ID}/dates`],
  ['a room', `/rooms/${ROOM_1}`],
  ['a new room', '/rooms/new'],
  ['a hotel', `/hotels/${A}`],
  ['a new hotel', '/hotels/new'],
])('a jump of a phone from %s', (_, from) => {
  it.each(
    [['/reservations', 'Reservations'] as const, ...PLACES].filter(([place]) => !from.startsWith(place)),
  )('to %s shows that place', async (place, title) => {
    const { router } = await open(from, createBookingRouter);
    expect(panel()).toBeTruthy();

    await jump(router, place);

    standsOn(title);
  });
});
