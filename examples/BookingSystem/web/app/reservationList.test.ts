// @vitest-environment jsdom
/** The list of reservations in the whole application, with the network replaced. */
import { cleanup, fireEvent, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { A, open, replyWith, ROOM_1, ROOM_OF_B, settle, wideWindow, type Reply } from '../test-support/application';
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

const application = (address: string) => open(address, createBookingRouter);
/** An answer and what follows from it can take longer than a pause on a busy computer. */
const sees = (check: () => void) => vi.waitFor(check, { timeout: 3000 });
const press = async (name: string) => {
  fireEvent.click(screen.getByRole('button', { name }), { detail: 1 });
  await settle();
};
const tab = async (name: RegExp) => {
  const trigger = screen.getByRole('tab', { name });
  fireEvent.pointerDown(trigger, { button: 0, pointerType: 'mouse' });
  fireEvent.mouseDown(trigger, { button: 0 });
  fireEvent.focus(trigger);
  fireEvent.click(trigger, { detail: 1 });
  await settle();
};
const text = () => document.body.textContent!;
const address = () => window.location.pathname + window.location.search;
const rows = () =>
  [...document.querySelectorAll('button[type="button"]')]
    .filter((button) => button.closest('[data-focus-key]'))
    .map((button) => button.closest('[data-focus-key]')!.getAttribute('data-focus-key'));

const reservation = (reservationId: string, changes: object = {}) => ({
  reservationId,
  hotelId: A,
  roomId: ROOM_1,
  roomName: 'A 101',
  start: '2099-01-05',
  end: '2099-01-08',
  status: 'Confirmed',
  confirmBy: null,
  proposal: null,
  ...changes,
});
const page = (ids: string[], total = ids.length): Reply => ({
  body: { items: ids.map((id) => reservation(id)), total },
});

/** The requests for reservations, by what they ask; the number at "Waiting" asks for one row. */
let asked: URLSearchParams[];
const found = (reply: (query: URLSearchParams) => Reply | undefined) => {
  asked = [];
  replyWith((url) => {
    if (url.pathname !== '/api/reservations/find') {
      return undefined;
    }
    asked.push(url.searchParams);

    return reply(url.searchParams);
  });
};
const listed = () => asked.filter((query) => query.get('take') !== '1');
const counts = () => asked.filter((query) => query.get('take') === '1');

describe('the list', () => {
  it('asks for the view and the filters of the address, and keeps them when the tab changes', async () => {
    found(() => page(['one']));
    await application(`/reservations?room=${ROOM_1}&from=2099-01-01&to=2099-01-09`);
    await sees(() => expect(rows()).toEqual(['one']));
    expect(Object.fromEntries(listed().at(-1)!)).toEqual({
      hotelId: A,
      view: 'Current',
      roomId: ROOM_1,
      start: '2099-01-01',
      end: '2099-01-09',
      skip: '0',
      take: '50',
    });

    await tab(/Past and cancelled/);

    await sees(() => expect(listed().at(-1)!.get('view')).toBe('Past'));
    expect(listed().at(-1)!.get('roomId')).toBe(ROOM_1);
    expect(address()).toContain('view=past');
    expect(address()).toContain('from=2099-01-01');
  });

  it('does not filter by a room of another hotel, and keeps the tab and the days', async () => {
    found(() => page(['one']));

    await application(`/reservations?view=past&room=${ROOM_OF_B}&from=2099-01-01&to=2099-01-09`);

    await sees(() => expect(rows()).toEqual(['one']));
    expect(listed().map((query) => query.get('roomId'))).not.toContain(ROOM_OF_B);
    expect(listed().at(-1)!.get('view')).toBe('Past');
    expect(listed().at(-1)!.get('start')).toBe('2099-01-01');
  });

  it('counts what waits whatever the filters are, and says the number at the tab', async () => {
    found((query) => (query.get('take') === '1' ? page(['w'], 4) : page([])));

    await application(`/reservations?room=${ROOM_1}&from=2099-01-01&to=2099-01-09`);

    await sees(() => expect(screen.getByRole('tab', { name: /Waiting/ }).textContent).toContain('4'));
    expect(counts().every((query) => !query.has('roomId') && !query.has('start'))).toBe(true);
    expect(text()).toContain('Nothing fits the filters');

    // The bar and the empty list each offer it.
    fireEvent.click(screen.getAllByRole('button', { name: 'Clear filters' })[0]!, { detail: 1 });
    await settle();
    await sees(() => expect(address()).toBe('/reservations'));
  });

  it('says the number at "Reservations" in the navigation on another place', async () => {
    found(() => page(['w'], 3));

    await application('/rooms');

    await sees(() => expect(screen.getByRole('link', { name: /Reservations/ }).closest('li')!.textContent).toContain('3'));
  });

  it('shows only the answer for the present tab', async () => {
    let answerCurrent: (reply: { body: unknown }) => void = () => {};
    found((query) =>
      query.get('view') === 'Current'
        ? new Promise((resolve) => (answerCurrent = resolve))
        : page(query.get('view') === 'Past' ? ['past'] : []),
    );
    await application('/reservations');

    await tab(/Past and cancelled/);
    await sees(() => expect(rows()).toEqual(['past']));
    answerCurrent({ body: { items: [reservation('current')], total: 1 } });
    await settle();

    expect(rows()).toEqual(['past']);
  });

  it('shows more, and a row that came twice because the list moved once', async () => {
    found((query) => (query.get('skip') === '0' ? page(['one', 'two'], 4) : page(['two', 'three'], 4)));
    await application('/reservations');
    await sees(() => expect(text()).toContain('Showing 2 of 4'));

    await press('Show more');

    await sees(() => expect(rows()).toEqual(['one', 'two', 'three']));
    expect(listed().at(-1)!.get('skip')).toBe('2');
    expect(screen.queryByRole('button', { name: 'Show more' })).toBeNull();
  });

  it('keeps the rows when the next page fails, and asks again for that page', async () => {
    let status = 500;
    found((query) =>
      query.get('skip') === '0' ? page(['one'], 2) : status === 200 ? page(['two'], 2) : { status, body: {} },
    );
    await application('/reservations');
    await sees(() => expect(rows()).toEqual(['one']));

    await press('Show more');
    await sees(() => expect(screen.getByRole('alert').textContent).toContain('Could not load the reservations'));
    expect(rows()).toEqual(['one']);

    status = 200;
    await press('Show more');

    await sees(() => expect(rows()).toEqual(['one', 'two']));
    expect(screen.queryByRole('alert')).toBeNull();
  });

  it.each([
    [500, 'Could not load the reservations'],
    [403, 'You no longer have access to this'],
  ])('says why there is no list after %i, and asks again', async (refusal, words) => {
    let status = refusal;
    found(() => (status === 200 ? page(['one']) : { status, body: {} }));
    await application('/reservations');
    await sees(() => expect(text()).toContain(words));

    status = 200;
    await press('Try again');

    await sees(() => expect(rows()).toEqual(['one']));
  });

  it('reads the list again when the time of a confirmation ends', async () => {
    let confirmBy: string | null = null;
    found(() => {
      confirmBy ??= new Date(Date.now() + 1500).toISOString();

      return { body: { items: [reservation('one', { status: 'Pending', confirmBy })], total: 1 } };
    });
    await application('/reservations');
    await sees(() => expect(text()).toContain('unconfirmed,'));
    const before = listed().length;

    await sees(() => expect(listed().length).toBeGreaterThan(before));
    await sees(() => expect(text()).toContain('time ran out'));
  });

  it('keeps the list and its filters while a panel is opened and closed', async () => {
    found(() => page(['one', 'two']));
    await application('/reservations?view=past');
    await sees(() => expect(rows()).toEqual(['one', 'two']));
    const reads = listed().length;

    fireEvent.click(document.querySelector('[data-focus-key="two"] button')!, { detail: 1 });
    await settle();
    expect(address()).toBe('/reservations/two?view=past');
    expect(rows()).toEqual(['one', 'two']);

    await press('Close');

    expect(address()).toBe('/reservations?view=past');
    expect(rows()).toEqual(['one', 'two']);
    expect(listed().length).toBe(reads);
  });

  it('works without the names of the rooms, except for the filter by room', async () => {
    replyWith((url) => {
      if (url.pathname === '/api/rooms') {
        return { status: 502, body: {} };
      }

      return url.pathname === '/api/reservations/find'
        ? { body: { items: [reservation('one', { roomName: null })], total: 1 } }
        : undefined;
    });

    await application('/reservations');

    await sees(() => expect(rows()).toEqual(['one']));
    expect(text()).toContain('Names of rooms are not available');
    expect(text()).toContain('No name');
    expect(screen.getByRole<HTMLInputElement>('combobox', { name: /Room/ }).disabled).toBe(true);
  });

  it('offers nothing to add to a user who only reads', async () => {
    replyWith((url) => {
      if (url.pathname === '/api/reservations/my-rights') {
        return { body: { rights: [{ permission: 'reservations.read', allHotels: true, hotels: [] }] } };
      }

      return undefined;
    });

    await application('/reservations');

    await sees(() => expect(text()).toContain('No current reservations'));
    expect(screen.queryByRole('button', { name: 'Add reservation' })).toBeNull();
  });
});
