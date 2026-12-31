// @vitest-environment jsdom
/** The two steps of a new reservation in the whole application, with the network replaced. */
import { act, cleanup, fireEvent, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, vi } from 'vitest';

import { A, it, open, replyWith, ROOM_1, ROOM_2, ROOM_OF_B, settle, toldFailures, wideWindow, type Reply } from '../test-support/application';
import { createBookingRouter } from './router';

vi.mock('../shared/session', () => ({
  currentToken: () => 'token',
  currentUserName: () => 'anna',
  signIn: vi.fn(),
  signOut: vi.fn(),
  signOutEverywhere: vi.fn(),
}));

const DAYS = 'arrival=2099-01-05&departure=2099-01-08&people=2';
const LATER = 'arrival=2099-02-02&departure=2099-02-03&people=2';

beforeEach(() => {
  localStorage.clear();
  wideWindow();
  Element.prototype.scrollIntoView = () => {};
});
afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const application = (address: string) => open(address, createBookingRouter);
const panel = () => document.querySelector('[data-workspace-surface="secondary"]:not([inert])')!;
const heading = () => panel()?.querySelector('h2[data-workspace-header-title]')?.textContent ?? null;
const shown = () => panel().textContent!;
const rooms = () => [...panel().querySelectorAll('[data-focus-key] button')].map((one) => one.textContent);
const press = async (name: string | RegExp) => {
  fireEvent.click(screen.getByRole('button', { name }), { detail: 1 });
  await settle();
};
/** An answer and what follows from it can take longer than a pause on a busy computer. */
const sees = (check: () => void) => vi.waitFor(check, { timeout: 3000 });
const address = () => window.location.pathname + window.location.search;

/** Says what the free rooms of a period are answered with. */
const freeRooms = (reply: (start: string) => Reply | undefined) =>
  replyWith((url) => (url.pathname.endsWith('/free-rooms') ? reply(url.searchParams.get('start')!) : undefined));
const free = (...ids: string[]) => ({ body: { items: ids.map((roomId) => ({ roomId, hotelId: A })) } });
const roomsOfHotel = (reply: Reply) =>
  replyWith((url) => (url.pathname === '/api/room-management/rooms' ? reply : undefined));

describe('the list of free rooms', () => {
  it('says that they cannot be checked when the answer is a refusal, and asks again', async () => {
    let status = 500;
    freeRooms(() => (status === 200 ? free(ROOM_1) : { status, body: {} }));
    await application(`/reservations/new?${DAYS}`);
    await sees(() => expect(shown()).toContain('Free rooms cannot be checked now'));
    expect(rooms()).toEqual([]);

    status = 200;
    await press('Try again');

    await sees(() => expect(rooms()).toEqual(['A 101']));
  });

  it('says that the access has gone when the right was taken away', async () => {
    freeRooms(() => ({ status: 403, body: {} }));

    await application(`/reservations/new?${DAYS}`);

    await sees(() => expect(shown()).toContain('You no longer have access to this'));
    expect(shown()).not.toContain('Free rooms cannot be checked now');
  });

  it('says that they cannot be checked when the answer is lost', async () => {
    freeRooms(() => ({ status: 0, body: '' }));

    await application(`/reservations/new?${DAYS}`);

    await sees(() => expect(shown()).toContain('Free rooms cannot be checked now'));
  });

  it('says after two seconds without an answer that it takes longer', async () => {
    freeRooms(() => 'never');
    await application(`/reservations/new?${DAYS}`);
    expect(shown()).not.toContain('This is taking longer than usual');

    await act(() => new Promise((done) => setTimeout(done, 2100)));

    expect(shown()).toContain('This is taking longer than usual');
  });

  it('shows only the answer for the present days when an earlier one comes late', async () => {
    let late!: (answer: ReturnType<typeof free>) => void;
    freeRooms((start) =>
      start === '2099-01-05' ? new Promise((done) => (late = done)) : free(ROOM_2),
    );
    const { router } = await application(`/reservations/new?${DAYS}`);
    router.history.push(`/reservations/new?${LATER}`);
    await settle();
    await sees(() => expect(rooms()).toEqual(['A 102']));

    late(free(ROOM_1));
    await settle();

    expect(rooms()).toEqual(['A 102']);
  });
});

describe('the summary', () => {
  it('keeps the days and people from the list to the summary and back', async () => {
    await application(`/reservations/new?${DAYS}`);

    await sees(() => expect(rooms()).toContain('A 102'));
    await press(/^A 102/);
    expect(heading()).toBe('Summary');
    expect(address()).toContain(`${DAYS}&stayRoom=${ROOM_2}`);
    expect(shown()).toContain('A 102');
    expect(shown()).toContain('Monday, 5 January');
    expect(screen.getByRole('button', { name: 'Reserve room' })).toHaveProperty('disabled', false);

    // Elsewhere than the row: the bar holds back a second click in the same place.
    fireEvent.click(screen.getByRole('button', { name: 'Choose another room' }), { detail: 1, clientX: 40, clientY: 700 });
    await settle();
    expect(heading()).toBe('New reservation');
    expect(address()).toContain(DAYS);
  });

  it('leads to the first step with the same days and people for a room of another hotel', async () => {
    await application(`/reservations/new/summary?${DAYS}&stayRoom=${ROOM_OF_B}`);

    expect(heading()).toBe('New reservation');
    expect(window.location.pathname).toBe('/reservations/new');
    expect(address()).toContain(DAYS);
    expect(shown()).not.toContain('B 201');
  });

  it('leads to the first step, which says why, when the arrival of the address has passed', async () => {
    const passed = 'arrival=2020-01-05&departure=2020-01-08&people=2';

    await application(`/reservations/new/summary?${passed}&stayRoom=${ROOM_1}`);

    expect(heading()).toBe('New reservation');
    expect(window.location.pathname).toBe('/reservations/new');
    expect(address()).toContain(passed);
    expect(screen.getByRole('alert').textContent).toMatch(/^The earliest possible arrival is tomorrow /);

    // Another number of people does not choose days.
    await act(async () => void fireEvent.click(screen.getByRole('button', { name: 'More people' })));
    await settle();
    expect(address()).toContain('arrival=2020-01-05&departure=2020-01-08&people=3');
    expect(screen.getByRole('alert')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Fewer people' })).toBeTruthy();
  });

  it('stays while the rooms cannot be read, and shows the room when they can', async () => {
    roomsOfHotel({ status: 500, body: {} });
    await application(`/reservations/new/summary?${DAYS}&stayRoom=${ROOM_1}`);
    expect(heading()).toBe('Summary');
    expect(shown()).toContain('Free rooms cannot be checked now');

    replyWith(undefined);
    await press('Try again');

    await sees(() => expect(shown()).toContain('A 101'));
    expect(window.location.pathname).toBe('/reservations/new/summary');
  });
});

it('does not let a reservation be added in a hotel without a room in use', async () => {
  roomsOfHotel({ body: { items: [], total: 0 } });

  await application('/reservations');

  expect(screen.getByRole('button', { name: 'Add reservation' })).toHaveProperty('disabled', true);
});

describe('the same room', () => {
  it('shows the room first when free, says when taken, updates on changed days, and omits a room of another hotel', async () => {
    freeRooms((start) => (start === '2099-01-05' ? free(ROOM_1, ROOM_2) : free(ROOM_2)));
    const { router } = await application(`/reservations/new?${DAYS}&sameRoom=${ROOM_1}`);

    await sees(() => expect(shown()).toContain('The same room'));
    expect(shown()).toContain('Other free rooms');
    expect(rooms()).toEqual(['A 101', 'A 102']);

    // Changing days to a period where A 101 is not free shows the taken line and keeps other free rooms.
    router.history.push(`/reservations/new?${LATER}&sameRoom=${ROOM_1}`);
    await settle();
    await sees(() =>
      expect(shown()).toContain('Room A 101 is not free in these days. Choose other days or another room.'),
    );
    expect(rooms()).toEqual(['A 102']);

    // A room of another hotel is left out.
    router.history.push(`/reservations/new?${DAYS}&sameRoom=${ROOM_OF_B}`);
    await settle();
    await sees(() => expect(rooms()).toEqual(['A 101', 'A 102']));
    expect(shown()).not.toContain('The same room');
    expect(shown()).not.toContain('B 201');
  });
});

describe('reserving that fails after the summary was left', () => {
  const summary = `/reservations/new/summary?${DAYS}&stayRoom=${ROOM_1}`;
  const pressed = async () => {
    let answer!: () => void;
    replyWith((url, { method }) =>
      method === 'POST' && url.pathname === '/api/reservations'
        ? new Promise((done) => (answer = () => done({ status: 500, body: {} })))
        : url.pathname.endsWith('/free-rooms')
          ? free(ROOM_1)
          : undefined,
    );
    await application(summary);
    await sees(() => expect(screen.getByRole('button', { name: 'Reserve room' })).toHaveProperty('disabled', false));
    await press('Reserve room');
    return async () => {
      await act(async () => answer());
      await settle();
    };
  };

  it('is told above the list after the arrow', async () => {
    const answer = await pressed();
    await press('Back: New reservation');

    await answer();

    await sees(() => expect(toldFailures()).toEqual(['Could not reserve room A 101A 101, 5 – 8 Jan 2099']));
    expect(panel().textContent).not.toContain('Could not reserve');
  });

  it('names the hotel of the room when another one was chosen meanwhile', async () => {
    const answer = await pressed();
    fireEvent.keyDown(screen.getByRole('combobox', { name: /Change hotel/ }), { key: 'Enter' });
    await settle();
    fireEvent.keyDown(screen.getByRole('option', { name: 'Hotel B' }), { key: 'Enter' });
    await settle();

    await answer();

    await sees(() =>
      expect(toldFailures()).toEqual(['Could not reserve room A 101A 101, 5 – 8 Jan 2099Hotel A']),
    );
  });

  it('stands only above the button in the summary', async () => {
    const answer = await pressed();

    await answer();

    await sees(() => expect(shown()).toContain('Could not reserve room A 101'));
    expect(toldFailures()).toEqual([]);
  });
});
