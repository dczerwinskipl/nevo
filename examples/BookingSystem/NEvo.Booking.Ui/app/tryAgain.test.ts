// @vitest-environment jsdom
/** Where the focus is after "Try again" in a panel, and what an address shows without a hotel. */
import { act, cleanup, fireEvent, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, vi } from 'vitest';

import { A, it, open, replyWith, ROOM_1, settle, wideWindow, type Reply } from '../test-support/application';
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
  Element.prototype.scrollIntoView = () => {};
});
afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const ID = 'e0000000-0000-0000-0000-000000000001';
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

type Answer = { status?: number; body: unknown };
const failed: Answer = { status: 500, body: {} };

/**
 * The requests for `path` fail until `holdBack()`; from then on they wait for the answer the test gives with the
 * returned function.
 */
function failing(path: string) {
  let next: Reply = failed;
  replyWith((url) => (url.pathname === `/api${path}` ? next : undefined));

  return function holdBack() {
    let give!: (answer: Answer) => void;
    next = new Promise<Answer>((done) => {
      give = done;
    });

    return async (answer: Answer) => {
      await act(async () => give(answer));
      await settle();
      await settle();
    };
  };
}

const application = (address: string) => open(address, createBookingRouter);
const panelHeading = () =>
  document.querySelector<HTMLElement>('[data-workspace-surface="secondary"]:not([inert]) h2[data-workspace-header-title]');
const retryButton = () =>
  document.querySelector<HTMLElement>('[data-workspace-surface="secondary"]:not([inert]) [data-retry]');
/** As with the keyboard: the button has the focus when it is pressed. */
async function tryAgain() {
  const button = retryButton()!;
  act(() => button.focus());
  fireEvent.click(button);
  await settle();
}

describe('"Try again" for a reservation that could not be loaded', () => {
  const start = async (step = '') => {
    const holdBack = failing(`/reservations/${ID}`);
    await application(`/reservations/${ID}${step}`);
    await vi.waitFor(() => expect(document.body.textContent).toContain('Could not load the reservation'), { timeout: 3000 });

    return holdBack;
  };

  it('keeps the focus in the panel while it is read and gives it to the state', async () => {
    const answer = (await start())();

    await tryAgain();

    expect(retryButton()).toBeNull();
    expect(document.activeElement).toBe(panelHeading());

    await answer({ body: reservation });

    expect(document.activeElement?.hasAttribute('data-panel-state')).toBe(true);
    expect(document.activeElement?.textContent).toContain('Confirmed');
  });

  it('gives the focus to the heading in "Change dates"', async () => {
    const answer = (await start('/dates'))();

    await tryAgain();
    await answer({ body: reservation });

    expect(document.body.textContent).toContain('Hold new dates');
    expect(document.activeElement).toBe(panelHeading());
  });

  it('gives the focus back to "Try again" when it failed again', async () => {
    const holdBack = await start();
    const answer = holdBack();

    await tryAgain();
    await answer(failed);

    expect(document.activeElement).toBe(retryButton());

    const second = holdBack();
    await tryAgain();
    await second({ body: reservation });

    expect(document.activeElement?.hasAttribute('data-panel-state')).toBe(true);
  });

  it('leaves the focus on the heading when the reservation is not here', async () => {
    const answer = (await start())();

    await tryAgain();
    await answer({ status: 404, body: {} });

    expect(document.body.textContent).toContain('This reservation is not here');
    expect(document.activeElement).toBe(panelHeading());
  });

  it.each([
    ['loaded', { body: reservation }],
    ['failed again', failed],
  ])('does not move the focus from the list when it is %s', async (_, result: Answer) => {
    const answer = (await start())();

    await tryAgain();
    const tab = screen.getAllByRole('tab', { hidden: true })[0]!;
    act(() => tab.focus());
    await answer(result);

    expect(document.activeElement).toBe(tab);
  });
});

describe('"Try again" in the other panels', () => {
  it.each([
    ['a room', '/room-management/rooms', `/rooms/${ROOM_1}`, { body: { items: [], total: 0 } }, 'This room is not here'],
    ['the free rooms of a new reservation', '/availability/free-rooms', '/reservations/new', undefined, 'No free rooms'],
  ])('keeps the focus in the panel of %s', async (_, path, address, result: Answer | undefined, said) => {
    const holdBack = failing(path);
    await application(address);
    await vi.waitFor(() => expect(retryButton()).not.toBeNull(), { timeout: 3000 });
    const first = holdBack();

    await tryAgain();

    expect(document.activeElement).toBe(panelHeading());
    await first(failed);
    expect(document.activeElement).toBe(retryButton());

    const second = holdBack();
    await tryAgain();
    await second(result ?? { body: { items: [], total: 0 } });

    expect(document.body.textContent).toContain(said);
    expect(document.activeElement).toBe(panelHeading());
  });
});

it('shows "Hotels" and asks for no reservation when there is no hotel to choose', async () => {
  const asked: string[] = [];
  replyWith((url) => {
    asked.push(url.pathname);
    if (url.pathname.endsWith('/my-rights')) {
      const rights = ['rooms.read', 'rooms.manage', 'hotels.manage', 'reservations.read', 'reservations.manage'];

      return { body: { rights: rights.map((permission) => ({ permission, allHotels: true, hotels: [] })) } };
    }

    return url.pathname === '/api/room-management/hotels' ? { body: { items: [], total: 0 } } : undefined;
  });

  await application(`/reservations/${ID}`);

  expect(window.location.pathname).toBe('/hotels');
  expect(screen.getByRole('heading', { level: 1, name: 'Hotels' })).toBeTruthy();
  expect(document.body.textContent).toContain('No hotels yet');
  expect(asked.filter((path) => path.startsWith(`/api/reservations/${ID}`))).toEqual([]);
});
