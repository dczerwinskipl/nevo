// @vitest-environment jsdom
/** What stands behind the panel of a reservation while the chosen hotel gives no right to reservations. */
import { act, cleanup, fireEvent, screen } from '@testing-library/react';
import { afterEach, beforeEach, expect, vi } from 'vitest';

import { A, B, it, open, replyWith, ROOM_OF_B, settle, wideWindow, type Reply } from '../test-support/application';
import { createBookingRouter } from './router';

vi.mock('../shared/session', () => ({
  currentToken: () => 'token',
  currentUserName: () => 'anna',
  signIn: vi.fn(),
  signOut: vi.fn(),
  signOutEverywhere: vi.fn(),
}));

const ID = 'e0000000-0000-0000-0000-000000000001';

/** The hotels of the requests for reservations, the number at "Waiting" among them. */
let asked: (string | null)[];
/** The answer for the one reservation, given when the test says so. */
let answer: (reply: { status?: number; body: unknown }) => void;

const reservation = (hotelId: string) => ({
  reservationId: ID,
  hotelId,
  roomId: ROOM_OF_B,
  roomName: 'B 201',
  start: '2099-01-05',
  end: '2099-01-08',
  status: 'Confirmed',
  confirmBy: null,
  proposal: null,
});

/** `reservations`: the hotels with the rights to reservations, or `unknown` when that service does not answer. */
function server(reservations: string[] | 'unknown') {
  asked = [];
  const one = new Promise<{ status?: number; body: unknown }>((done) => {
    answer = done;
  });
  replyWith((url): Reply | undefined => {
    if (url.pathname === '/api/reservations/my-rights') {
      return reservations === 'unknown'
        ? { status: 500, body: {} }
        : {
            body: {
              rights: ['reservations.read', 'reservations.manage'].map((permission) => ({
                permission,
                allHotels: false,
                hotels: reservations,
              })),
            },
          };
    }
    if (url.pathname === '/api/reservations/find') {
      asked.push(url.searchParams.get('hotelId'));

      return { body: { items: [], total: 0 } };
    }

    return url.pathname === `/api/reservations/${ID}` ? one : undefined;
  });
}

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
const reply = async (body: unknown, status?: number) => {
  await act(async () => answer({ status, body }));
  await settle();
  await settle();
};
const chosen = () =>
  screen.getByRole('combobox', { name: /Change hotel/ }).getAttribute('aria-label')!.replace('Change hotel: ', '');
const greyLines = () => document.querySelectorAll('[data-row-placeholder]').length;
const panelHeading = () =>
  document.querySelector<HTMLElement>('[data-workspace-surface="secondary"]:not([inert]) h2[data-workspace-header-title]');
/** No tabs, filters, empty list or failed list: only the title of the page. */
const listIsAbsent = () => {
  expect(screen.getByRole('heading', { level: 1, name: 'Reservations' })).toBeTruthy();
  expect(screen.queryAllByRole('tab')).toEqual([]);
  expect(screen.queryByRole('button', { name: 'Days of stay' })).toBeNull();
  expect(document.body.textContent).not.toMatch(/No current reservations|Could not load the reservations/);
};

it.each(['', '/dates'])(
  'neither reads nor shows the list before the hotel of /reservations/{id}%s is known, then shows that hotel',
  async (step) => {
    server([B]);
    await application(`/reservations/${ID}${step}`);

    expect(chosen()).toBe('Hotel A');
    listIsAbsent();
    expect(greyLines()).toBe(5);
    expect(asked).toEqual([]);
    const heading = panelHeading();
    expect(heading).not.toBeNull();

    await reply(reservation(B));

    expect(chosen()).toBe('Hotel B');
    expect(window.location.pathname).toBe(`/reservations/${ID}${step}`);
    expect(screen.getAllByRole('tab', { hidden: true })).toHaveLength(3);
    expect(greyLines()).toBe(0);
    expect(asked.length).toBeGreaterThan(0);
    expect(new Set(asked)).toEqual(new Set([B]));
    // The panel was not built again.
    expect(panelHeading()).toBe(heading);
    expect(document.activeElement).toBe(heading);
  },
);

it.each([
  ['is not here', 404, {}, 'This reservation is not here'],
  ['cannot be loaded', 500, {}, 'Could not load the reservation'],
  ['is of a hotel that cannot be chosen', 200, reservation('hotel-nobody-can-choose'), 'This reservation is not here'],
])('has only the title behind the panel of a reservation that %s', async (_, status, body, said) => {
  server([B]);
  await application(`/reservations/${ID}`);

  await reply(body, status);

  expect(document.body.textContent).toContain(said);
  listIsAbsent();
  expect(greyLines()).toBe(0);
  expect(asked).toEqual([]);
});

it('leads from "Back to reservations" to the start page', async () => {
  server([B]);
  await application(`/reservations/${ID}`);
  await reply({}, 404);

  fireEvent.click(screen.getByRole('button', { name: 'Back to reservations' }), { detail: 1 });
  await settle();
  await settle();

  expect(window.location.pathname).toBe('/rooms');
  expect(asked).toEqual([]);
});

it('reads the list as usual when the rights to reservations are not known', async () => {
  server('unknown');

  await application(`/reservations/${ID}`);

  expect(asked).toContain(A);
  expect(screen.getAllByRole('tab', { hidden: true })).toHaveLength(3);
});
