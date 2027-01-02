// @vitest-environment jsdom
/** The panel of a reservation in the whole application, with the network replaced by a small booking system. */
import { focusManager } from '@tanstack/react-query';
import { act, cleanup, fireEvent, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, vi } from 'vitest';

import { A, B, it, open, replyWith, ROOM_1, ROOM_2, settle, toldFailures, wideWindow, type Reply } from '../test-support/application';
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
  server();
});
afterEach(() => {
  cleanup();
  focusManager.setFocused(undefined);
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const ID = 'e0000000-0000-0000-0000-000000000001';
const soon = () => new Date(Date.now() + 10 * 60_000).toISOString();
const past = () => new Date(Date.now() - 60_000).toISOString();

interface Row {
  version: string;
  reservationId: string;
  hotelId: string;
  roomId: string;
  roomName: string;
  start: string;
  end: string;
  status: string;
  confirmBy: string | null;
  proposal: { start: string; end: string; confirmBy: string } | null;
}

const row = (changes: Partial<Row> = {}): Row => ({
  version: '12345678901234567890123456789012',
  reservationId: ID,
  hotelId: A,
  roomId: ROOM_1,
  roomName: 'A 101',
  start: '2099-01-05',
  end: '2099-01-08',
  status: 'Pending',
  confirmBy: soon(),
  proposal: null,
  ...changes,
});
const ranOut = (changes: Partial<Row> = {}) => row({ confirmBy: past(), ...changes });

/** What the services hold, and what the panel sends to them. */
let rows: Map<string, Row>;
let sent: { path: string; body: Record<string, string> }[];
let asked: string[];
/** Which rooms are free for any days. */
let free: string[];
/** Answers in place of the usual ones, by "METHOD path"; each is used while it is there. */
let instead: Map<string, () => Reply | undefined>;

const refused = (nevoCode: string): Reply => ({ status: 409, body: { nevoCode } });
const failure = (status: number): Reply => ({ status, body: {} });

/** The identities of the "Reserve again" commands that were done. */
let reserved: Set<string>;

function write(path: string, body: Record<string, string>) {
  const id = body.reservationId!;
  if (path === '/reservations/reserve-again') {
    if (reserved.has(body.operationId!)) {
      return;
    }
    reserved.add(body.operationId!);
    const former = rows.get(id)!;
    const made = body.newReservationId!;
    rows.set(made, row({ reservationId: made, roomId: former.roomId, start: former.start, end: former.end }));
    rows.set(id, { ...former, status: 'Cancelled', confirmBy: null });
    return;
  }
  if (path === '/reservations') {
    rows.set(id, row({ ...(body as unknown as Row), roomName: 'A 101' }));
    return;
  }
  const changed = path.endsWith('/confirm') ? 'Confirmed' : 'Cancelled';
  rows.set(id, { ...rows.get(id)!, status: changed, confirmBy: null });
}

function server(...held: Row[]) {
  rows = new Map((held.length ? held : [row()]).map((one) => [one.reservationId, one]));
  sent = [];
  asked = [];
  reserved = new Set();
  free = [ROOM_1];
  instead = new Map();
  replyWith((url, request) => {
    const path = url.pathname.replace('/api', '');
    const one = /^\/reservations\/([0-9a-f-]{36})$/.exec(path)?.[1];
    const key = `${request.method} ${one ? '/reservations/{id}' : path}`;
    asked.push(`${key}${url.search}`);
    if (request.method === 'POST') {
      sent.push({ path, body: request.body as Record<string, string> });
    }
    const other = instead.get(key)?.();
    if (other) {
      return other;
    }
    if (request.method === 'POST') {
      const body = request.body as Record<string, string>;
      if (path !== '/reservations') {
        const current = rows.get(body.reservationId!);
        if (!current) {
          return failure(404);
        }
        if (body.version && body.version !== current.version && !reserved.has(body.operationId ?? '')) {
          return refused('concurrency-conflict');
        }
      }
      write(path, body);
      return { body: {} };
    }
    if (one) {
      const found = rows.get(one);
      return found ? { body: { ...found } } : failure(404);
    }
    if (path === '/reservations/find') {
      const query = url.searchParams;
      const items = [...rows.values()].filter(
        (each) =>
          each.hotelId === query.get('hotelId') &&
          each.status !== 'Cancelled' &&
          (query.get('view') !== 'Waiting' || each.status === 'Pending') &&
          (!query.get('roomId') || each.roomId === query.get('roomId')),
      );
      return { body: { items, total: items.length } };
    }
    if (path === '/availability/free-rooms') {
      const items = free.map((roomId) => ({ roomId, name: 'A 101', capacity: 2 }));
      return { body: { items, total: items.length } };
    }
    return undefined;
  });
}

const application = (address = `/reservations/${ID}`) => open(address, createBookingRouter);
const sees = (check: () => void) => vi.waitFor(check, { timeout: 3000 });
/** As a browser does it: the pressed button has the focus. */
const press = async (name: string) => {
  const pressed = screen.getByRole('button', { name });
  act(() => pressed.focus());
  fireEvent.click(pressed, { detail: 1 });
  await settle();
};
const button = (name: string) => screen.queryByRole('button', { name });
const panel = () => document.querySelector('[data-panel]')?.textContent ?? '';
const state = () => document.querySelector('[data-panel-state]')?.textContent ?? '';
const focusedState = () => document.activeElement?.hasAttribute('data-panel-state');
const posts = () => sent.map(({ path }) => path);
const seesState = (words: string) => sees(() => expect(state()).toContain(words));
/** Longer than the bar holds back the second click of a double click. */
const pause = () => act(() => new Promise((done) => setTimeout(done, 800)));
const cancel = async () => {
  await press('Cancel reservation');
  expect(document.activeElement?.textContent).toBe('Keep reservation');
  await pause();
  await press('Cancel reservation');
};

describe('reserving from the summary', () => {
  const summary = '/reservations/new/summary?arrival=2099-01-05&departure=2099-01-08&people=2&stayRoom=' + ROOM_1;
  const start = async () => {
    const app = await application(summary);
    await sees(() => expect(button('Reserve room')).toBeTruthy());
    return app;
  };

  it('creates one hold, refreshes the list and hands over to confirmation', async () => {
    const { router } = await application('/reservations/new?arrival=2099-01-05&departure=2099-01-08');
    await sees(() => expect(button('A 101')).toBeTruthy());
    await press('A 101');
    expect(posts()).toEqual([]);
    asked = [];
    await pause();
    await press('Reserve room');
    await seesState('Unconfirmed');
    const reservationId = sent[0]!.body.reservationId;
    expect(sent[0]!.body).toEqual({ operationId: expect.any(String), reservationId, hotelId: A, roomId: ROOM_1, start: '2099-01-05', end: '2099-01-08' });
    expect(location.pathname).toBe('/reservations/' + reservationId);
    expect(location.search).not.toContain('stayRoom');
    expect(asked.some((request) => request.includes('view=Waiting'))).toBe(true);
    expect(asked.some((request) => request.includes('view=Current'))).toBe(true);
    await press('Confirm reservation');
    expect(posts()).toEqual(['/reservations']);
    await pause();
    await press('Confirm reservation');
    await seesState('Confirmed');
    router.history.back();
    await sees(() => expect(location.pathname).toBe('/reservations/new'));
    // Above the usual limit: its pauses and presses alone take some 3.5 seconds, and more beside the other files.
  }, 15_000);

  it.each(['room.not-available', 'room.unknown', 'room.inactive'])('refreshes the choice after %s', async (code) => {
    await start();
    free = [ROOM_2];
    instead.set('POST /reservations', () => refused(code));
    await press('Reserve room');
    await sees(() => expect(panel()).toContain('Room A 101 is no longer free'));
    expect(location.pathname).toBe('/reservations/new');
    expect(location.search).toContain('arrival=2099-01-05');
    await sees(() => expect(panel()).toContain('A 102'));
  });

  it('puts a refused arrival back at the calendar', async () => {
    await start();
    instead.set('POST /reservations', () => refused('reservation.period-not-in-future'));
    await press('Reserve room');
    await sees(() => expect(panel()).toContain('The earliest possible arrival'));
    expect(location.pathname).toBe('/reservations/new');
  });

  it.each([failure(0), failure(500), failure(503)])('keeps the id on retry after %j', async (error) => {
    await start();
    instead.set('POST /reservations', () => error);
    await press('Reserve room');
    await sees(() => expect(panel()).toContain('Could not reserve room A 101'));
    write('/reservations', sent[0]!.body);
    instead.set('POST /reservations', () => ({ body: { version: row().version } }));
    await pause();
    await press('Reserve room');
    await seesState('Unconfirmed');
    expect(sent[1]!.body).toEqual(sent[0]!.body);
    expect(location.pathname).toBe('/reservations/' + sent[0]!.body.reservationId);
  });

  it('makes a fresh id when another room is chosen, and refreshes lists and free rooms after a lost answer', async () => {
    free = [ROOM_1, ROOM_2];
    await start();
    asked = [];
    // Simulate a hold stored on the server whose answer was lost.
    instead.set('POST /reservations', () => {
      write('/reservations', sent[sent.length - 1]!.body);
      free = [ROOM_2];
      return failure(500);
    });
    await press('Reserve room');
    await sees(() => expect(panel()).toContain('Could not reserve room A 101'));
    expect(asked.some((request) => request.includes('view=Waiting'))).toBe(true);
    instead.delete('POST /reservations');
    await pause();
    await press('Choose another room');
    await sees(() => expect(panel()).toContain('A 102'));
    expect(asked.some((request) => request.includes('/availability/free-rooms'))).toBe(true);
    expect(panel()).not.toContain('A 101');
    await press('A 102');
    await pause();
    await press('Reserve room');
    expect(sent[1]!.body.reservationId).not.toBe(sent[0]!.body.reservationId);
    expect(sent[1]!.body.roomId).toBe(ROOM_2);
  });

  it('clears the lost-room message when another room is chosen and held', async () => {
    const { router } = await start();
    free = [ROOM_2];
    instead.set('POST /reservations', () => refused('room.not-available'));
    await press('Reserve room');
    await sees(() => expect(panel()).toContain('Room A 101 is no longer free'));
    await sees(() => expect(button('A 102')).toBeTruthy());
    instead.delete('POST /reservations');
    await press('A 102');
    await pause();
    await press('Reserve room');
    await seesState('Unconfirmed');
    router.history.back();
    await sees(() => expect(location.pathname).toBe('/reservations/new'));
    expect(panel()).not.toContain('Room A 101 is no longer free');
  });

  it('tries only the read again when the hold succeeded', async () => {
    await start();
    instead.set('GET /reservations/{id}', () => failure(500));
    await press('Reserve room');
    await seesState('Room A 101 is held');
    expect(panel()).toContain('Until when could not be read. The reservation is waiting for confirmation.');
    expect(panel()).not.toContain('Time to confirm');
    instead.delete('GET /reservations/{id}');
    await press('Try again');
    await seesState('Unconfirmed');
    expect(posts()).toEqual(['/reservations']);
  });

  it('keeps the id for a list filter but starts again for other days', async () => {
    const { router } = await start();
    instead.set('POST /reservations', () => failure(500));
    await press('Reserve room');
    await router.navigate({ to: summary + '&view=waiting', replace: true } as never);
    await pause();
    await press('Reserve room');
    expect(sent[1]!.body).toEqual(sent[0]!.body);
    await router.navigate({ to: summary.replace('2099-01-08', '2099-01-09') } as never);
    await pause();
    await press('Reserve room');
    expect(sent[2]!.body.end).toBe('2099-01-09');
    expect(sent[2]!.body.reservationId).not.toBe(sent[0]!.body.reservationId);
  });

  it.each([true, false])('waits for rights when unknown, and shows access lost on 403 when known (unknown=%s)', async (unknown) => {
    const rights = 'GET /reservations/my-rights';
    if (unknown) instead.set(rights, () => failure(500));
    await start();
    asked = [];
    if (unknown) {
      // N8: while rights are unknown, Reserve room is disabled and the panel offers to retry reading rights.
      expect(button('Reserve room')).toHaveProperty('disabled', true);
      expect(panel()).toContain('Could not load the reservations');
      return;
    }
    instead.set('POST /reservations', () => failure(403));
    await press('Reserve room');
    await sees(() => expect(panel()).toContain('You no longer have access to this'));
    expect(asked.includes(rights)).toBe(false);
    expect(panel()).toContain('A 101');
  });

  it.each([true, false])('leaves the user where they went (hotel switch=%s)', async (switchHotel) => {
    const { router } = await start();
    let done!: () => void;
    instead.set('POST /reservations', () => new Promise((resolve) => {
      done = () => resolve({ body: {} });
    }));
    await press('Reserve room');
    expect(button('Reserving')?.getAttribute('aria-disabled')).toBe('true');
    if (switchHotel) {
      fireEvent.keyDown(screen.getByRole('combobox', { name: /Change hotel/ }), { key: 'Enter' });
      await settle();
      fireEvent.keyDown(screen.getByRole('option', { name: 'Hotel B' }), { key: 'Enter' });
    } else {
      await router.navigate({ to: '/rooms' });
    }
    await settle();
    await act(async () => done());
    await sees(() => expect(document.body.textContent).toContain('The room is waiting for a confirmation'));
    expect(toldFailures()).toEqual([]);
    expect(sent[0]!.body.hotelId).toBe(A);
    expect(location.pathname).toBe(switchHotel ? '/reservations' : '/rooms');
    if (switchHotel) expect(screen.getByRole('combobox', { name: /Change hotel: Hotel B/ })).toBeTruthy();
  });
});

describe('confirming', () => {
  it('sends with version, shows the new state with the focus on it, and counts anew', async () => {
    await application();
    await seesState('Unconfirmed');
    expect(panel()).toContain('A 101');
    // The panel has opened and taken the focus before anybody can press.
    await pause();
    asked = [];

    await press('Confirm reservation');

    await seesState('Confirmed');
    expect(sent).toEqual([{ path: '/reservations/confirm', body: { hotelId: A, reservationId: ID, version: row().version, operationId: expect.any(String) } }]);
    expect(asked[0]).toBe('POST /reservations/confirm');
    expect(asked.some((request) => request.includes('view=Waiting'))).toBe(true);
    expect(focusedState()).toBe(true);
    expect(document.body.textContent).toContain('The room is reserved');
    expect(button('Confirm reservation')).toBeNull();
  });

  it('refuses with conflict when somebody has changed it meanwhile, and shows the present state', async () => {
    await application();
    await seesState('Unconfirmed');
    rows.set(ID, row({ version: 'v-changed', status: 'Cancelled', confirmBy: null }));

    await press('Confirm reservation');

    await seesState('Cancelled');
    expect(panel()).toContain('Somebody has just changed this reservation');
    expect(posts()).toEqual(['/reservations/confirm']);
  });

  it.each(['reservation.cancelled', 'concurrency-conflict'])('takes %s as a change by somebody', async (code) => {
    await application();
    await seesState('Unconfirmed');
    instead.set('POST /reservations/confirm', () => {
      rows.set(ID, row({ status: 'Cancelled', confirmBy: null }));
      return refused(code);
    });

    await press('Confirm reservation');

    await seesState('Cancelled');
    expect(panel()).toContain('Somebody has just changed this reservation');
  });

  it('shows that the time ran out when the hold has ended, also before the clock here says so', async () => {
    await application();
    await seesState('Unconfirmed');
    instead.set('POST /reservations/confirm', () => refused('hold.expired'));
    await pause();

    await press('Confirm reservation');

    await seesState('Time ran out');
    expect(button('Reserve again')).toBeTruthy();
    expect(focusedState()).toBe(true);
  });

  it.each([
    ['a failure of a service', failure(500)],
    ['a lost answer', failure(0)],
  ])('says at the button that confirming failed, after %s', async (_, reply) => {
    await application();
    await seesState('Unconfirmed');
    instead.set('POST /reservations/confirm', () => reply);

    await press('Confirm reservation');

    await sees(() => expect(panel()).toContain('Could not confirm the reservation'));
    expect(state()).toContain('Unconfirmed');
    expect(button('Confirm reservation')).toBeTruthy();
  });

  it('changes the state by itself when the time is over', async () => {
    server(row({ confirmBy: new Date(Date.now() + 1500).toISOString() }));

    await application();
    await seesState('Unconfirmed');

    await seesState('Time ran out');
    expect(sent).toEqual([]);
  });

  it('does not believe that the room is taken while its own hold is just ending', async () => {
    const until = Date.now() + 1500;
    server(row({ confirmBy: new Date(until).toISOString() }));
    // Availability keeps the hold half a second longer than the time of the reservation.
    instead.set('GET /availability/free-rooms', () =>
      Date.now() < until + 500 ? { body: { items: [], total: 0 } } : undefined,
    );

    await application();
    await seesState('Unconfirmed');
    await seesState('Time ran out');
    expect(state()).not.toContain('no longer free');

    await vi.waitFor(() => expect(state()).toContain('still free'), { timeout: 6000 });
    expect(button('Reserve again')).toBeTruthy();
  });

  it('takes the actions away when the right is gone', async () => {
    await application();
    await seesState('Unconfirmed');
    instead.set('POST /reservations/confirm', () => failure(403));

    await press('Confirm reservation');

    await sees(() => expect(panel()).toContain('You no longer have access to this'));
    expect(button('Confirm reservation')).toBeNull();
    expect(button('Cancel reservation')).toBeNull();
  });

  it('does not call a done action failed when the reading fails, and "Try again" only reads', async () => {
    await application();
    await seesState('Unconfirmed');
    instead.set('POST /reservations/confirm', () => {
      instead.set('GET /reservations/{id}', () => failure(500));
      write('/reservations/confirm', { reservationId: ID });
      return { body: {} };
    });

    await press('Confirm reservation');

    await seesState('Done, but the present state could not be read');
    expect(panel()).not.toContain('Could not confirm');
    expect(button('Confirm reservation')).toBeNull();

    await press('Try again');
    expect(state()).toContain('Done, but the present state could not be read');
    expect(document.activeElement).toBe(button('Try again'));

    instead.delete('GET /reservations/{id}');
    await press('Try again');

    await seesState('Confirmed');
    expect(posts()).toEqual(['/reservations/confirm']);
    expect(focusedState()).toBe(true);
  });

  it('says that it is done, also when the reservation was read again while it was under way', async () => {
    await application();
    await seesState('Unconfirmed');
    let answer!: () => void;
    instead.set(
      'POST /reservations/confirm',
      () => new Promise((done) => (answer = () => done({ body: {} }))),
    );
    await press('Confirm reservation');
    asked = [];
    await pause();
    await act(async () => {
      focusManager.setFocused(false);
      focusManager.setFocused(true);
    });
    await settle();
    expect(asked).toContain('GET /reservations/{id}');

    instead.set('GET /reservations/{id}', () => failure(500));
    await act(async () => answer());

    await seesState('Done, but the present state could not be read');
    expect(button('Confirm reservation')).toBeNull();
  });

  it('takes its own confirming as done when the answer was lost and it is pressed again', async () => {
    await application();
    await seesState('Unconfirmed');
    instead.set('POST /reservations/confirm', () => {
      write('/reservations/confirm', { reservationId: ID });
      return failure(0);
    });
    await pause();
    await press('Confirm reservation');
    await sees(() => expect(panel()).toContain('Could not confirm the reservation'));
    await pause();

    instead.set('POST /reservations/confirm', () => ({ body: { version: row().version } }));
    await press('Confirm reservation');

    await seesState('Confirmed');
    expect(panel()).not.toContain('Somebody has just changed');
    expect(document.body.textContent).toContain('The room is reserved');
    expect(sent).toHaveLength(2);
    expect(sent.slice(1)).toEqual(Array(1).fill(sent[0]));
  });

  it('remembers a lost confirmation even when the next check also fails', async () => {
    await application();
    await seesState('Unconfirmed');
    instead.set('POST /reservations/confirm', () => {
      write('/reservations/confirm', { reservationId: ID });
      return failure(0);
    });
    await press('Confirm reservation');
    instead.set('GET /reservations/{id}', () => failure(500));
    await pause();
    await press('Confirm reservation');
    expect(panel()).toContain('Could not confirm');
    instead.delete('GET /reservations/{id}');
    await pause();
    instead.set('POST /reservations/confirm', () => ({ body: { version: row().version } }));
    await press('Confirm reservation');

    await seesState('Confirmed');
    expect(panel()).not.toContain('Somebody has just changed');
    expect(sent).toHaveLength(3);
    expect(sent.slice(1)).toEqual(Array(2).fill(sent[0]));
  });

  it('says that it was tried, after confirming a hold that ended long ago', async () => {
    server(ranOut());
    free = [];
    await application();
    await seesState('may still have the room');
    instead.set('POST /reservations/confirm', () => refused('hold.expired'));
    await pause();

    await press('Try to confirm');

    await seesState('The confirmation was tried: this reservation no longer has the room.');
    expect(posts()).toEqual(['/reservations/confirm']);
    expect(state()).toContain('no longer free');
    expect(state()).not.toContain('may still have the room');
    expect(button('Try to confirm')).toBeNull();
    expect(button('Cancel reservation')).toBeTruthy();
    expect(focusedState()).toBe(true);
  });

  it.each([500, 0])('keeps "Try to confirm" after a failure (%i)', async (status) => {
    server(ranOut());
    free = [];
    await application();
    await seesState('may still have the room');
    instead.set('POST /reservations/confirm', () => failure(status));
    await pause();

    await press('Try to confirm');

    await sees(() => expect(panel()).toContain('Could not confirm the reservation'));
    expect(state()).toContain('may still have the room');
    expect(state()).not.toContain('The confirmation was tried');
    expect(button('Try to confirm')).toBeTruthy();
  });

  it('says it for new dates too, and new dates held afterwards start without it', async () => {
    const dates = { start: '2099-02-01', end: '2099-02-04' };
    const moved = (confirmBy: string) => row({ status: 'Confirmed', confirmBy: null, proposal: { ...dates, confirmBy } });
    server(moved(soon()));
    free = [];
    await application();
    await seesState('New dates unconfirmed');
    instead.set('POST /reservations/confirm', () => refused('hold.expired'));
    await pause();

    await press('Confirm new dates');

    await vi.waitFor(() => expect(state()).toContain('the room is no longer held for the new dates'), { timeout: 6000 });
    expect(button('Try to confirm')).toBeNull();
    expect(button('Keep present dates')).toBeTruthy();

    rows.set(ID, moved(past()));
    await act(async () => {
      focusManager.setFocused(false);
      focusManager.setFocused(true);
    });

    await seesState('may still have the room');
    expect(state()).not.toContain('The confirmation was tried');
    expect(button('Try to confirm')).toBeTruthy();
  });

  it('starts another reservation without the result', async () => {
    const other = 'e0000000-0000-0000-0000-000000000002';
    server(ranOut(), ranOut({ reservationId: other }));
    free = [];
    const { router } = await application();
    await seesState('may still have the room');
    instead.set('POST /reservations/confirm', () => refused('hold.expired'));
    await press('Try to confirm');
    await seesState('The confirmation was tried');

    await act(() => router.navigate({ to: '/reservations/$reservationId', params: { reservationId: other } }));

    await seesState('may still have the room');
    expect(state()).not.toContain('The confirmation was tried');
    expect(button('Try to confirm')).toBeTruthy();
  });

  it('counts from the answer that the time is over, when the clock here is far behind', async () => {
    server(row());
    free = [];
    await application();
    await seesState('Unconfirmed');
    instead.set('POST /reservations/confirm', () => refused('hold.expired'));
    await pause();

    await press('Confirm reservation');

    await seesState('Time ran out');
    await vi.waitFor(() => expect(state()).toContain('The confirmation was tried'), { timeout: 6000 });
    expect(button('Try to confirm')).toBeNull();
    expect(focusedState()).toBe(true);
  });

  it('changes nothing elsewhere with an answer that comes after the panel is closed', async () => {
    const { router } = await application();
    await seesState('Unconfirmed');
    let answer!: () => void;
    instead.set(
      'POST /reservations/confirm',
      () => new Promise((done) => (answer = () => done({ status: 500, body: {} }))),
    );
    await press('Confirm reservation');
    await act(() => router.navigate({ to: '/reservations' }));
    await settle();
    asked = [];

    await act(async () => answer());
    await settle();

    expect(window.location.pathname).toBe('/reservations');
    expect(toldFailures()).toEqual(['Could not confirm the reservationA 101, 5 – 8 Jan 2099']);
    expect(asked.some((request) => request.startsWith('GET /reservations/find'))).toBe(true);
  });
});

describe('cancelling', () => {
  it('asks, sends with version, and puts the focus on the new state', async () => {
    await application();
    await seesState('Unconfirmed');

    await cancel();

    await seesState('Cancelled');
    expect(sent).toEqual([{ path: '/reservations/cancel', body: { hotelId: A, reservationId: ID, version: row().version, operationId: expect.any(String) } }]);
    expect(focusedState()).toBe(true);
    expect(document.body.textContent).toContain('Reservation cancelled');
    expect(button('New reservation in these dates')).toBeTruthy();
  });

  it.each(['reservation.cancelled', 'concurrency-conflict'])('takes %s as a change by somebody', async (code) => {
    await application();
    await seesState('Unconfirmed');
    instead.set('POST /reservations/cancel', () => {
      rows.set(ID, row({ status: 'Confirmed', confirmBy: null }));
      return refused(code);
    });

    await cancel();

    await seesState('Confirmed');
    expect(panel()).toContain('Somebody has just changed this reservation');
  });

  it('says that it failed, after a lost answer', async () => {
    await application();
    await seesState('Unconfirmed');
    instead.set('POST /reservations/cancel', () => failure(0));

    await cancel();

    await sees(() => expect(panel()).toContain('Could not cancel the reservation'));
    expect(state()).toContain('Unconfirmed');
  });

  it('does not call a done cancel failed when the reading fails, and "Try again" only reads', async () => {
    await application();
    await seesState('Unconfirmed');
    instead.set('POST /reservations/cancel', () => {
      instead.set('GET /reservations/{id}', () => failure(500));
      write('/reservations/cancel', { reservationId: ID });
      return { body: {} };
    });

    await cancel();

    await seesState('Done, but the present state could not be read');
    expect(panel()).not.toContain('Could not cancel');
    expect(button('Cancel reservation')).toBeNull();
    await sees(() => expect(focusedState()).toBe(true));

    instead.delete('GET /reservations/{id}');
    await press('Try again');

    await seesState('Cancelled');
    expect(posts()).toEqual(['/reservations/cancel']);
    expect(focusedState()).toBe(true);
  });

  it('takes its own cancel as done when the answer was lost and it is pressed again', async () => {
    await application();
    await seesState('Unconfirmed');
    instead.set('POST /reservations/cancel', () => {
      write('/reservations/cancel', { reservationId: ID });
      return failure(0);
    });
    await cancel();
    await sees(() => expect(panel()).toContain('Could not cancel the reservation'));
    await pause();

    // The question stays open after a failure.
    instead.set('POST /reservations/cancel', () => ({ body: { version: row().version } }));
    await press('Cancel reservation');

    await seesState('Cancelled');
    expect(panel()).not.toContain('Somebody has just changed');
    expect(document.body.textContent).toContain('Reservation cancelled');
    expect(sent).toHaveLength(2);
    expect(sent.slice(1)).toEqual(Array(1).fill(sent[0]));
  });

  it('says that the reservation is not here when it is gone on cancel', async () => {
    await application();
    await seesState('Unconfirmed');
    rows.delete(ID);

    await cancel();

    await sees(() => expect(panel()).toContain('This reservation is not here'));
    expect(posts()).toEqual(['/reservations/cancel']);
  });
});

describe('reserving again', () => {
  const again = async () => {
    server(ranOut());
    const opened = await application();
    await seesState('Time ran out');
    return opened;
  };
  const PATH = '/reservations/reserve-again';
  const requests = () => sent.filter(({ path }) => path === PATH).map(({ body }) => body);
  /** The service does what it is asked, and its answer does not come back. */
  const loseTheAnswer = () =>
    instead.set(`POST ${PATH}`, () => {
      write(PATH, sent.at(-1)!.body);
      return failure(0);
    });

  it('sends one command and shows the new reservation', async () => {
    await again();

    await press('Reserve again');

    await seesState('Unconfirmed');
    expect(posts()).toEqual([PATH]);
    expect(requests()[0]).toEqual({
      hotelId: A,
      reservationId: ID,
      newReservationId: expect.any(String),
      version: row().version,
      operationId: expect.any(String),
    });
    expect(window.location.pathname).toBe(`/reservations/${requests()[0]!.newReservationId}`);
    await sees(() => expect(focusedState()).toBe(true));
  });

  it.each(['room.not-available', 'room.unknown'])('keeps the old one on %s', async (code) => {
    await again();
    instead.set(`POST ${PATH}`, () => {
      free = [ROOM_2];
      return refused(code);
    });

    await press('Reserve again');

    await sees(() => expect(panel()).toContain('The room could not be reserved again'));
    expect(state()).toContain('The room is no longer free');
    expect(button('Try to confirm')).toBeTruthy();
    expect(posts()).toEqual([PATH]);
  });

  it('says that the day of arrival has passed when the service says so', async () => {
    await again();
    instead.set(`POST ${PATH}`, () => refused('reservation.period-not-in-future'));

    await press('Reserve again');

    await seesState('The day of arrival has passed');
    expect(button('Reserve again')).toBeNull();
  });

  it.each(['reservation.not-waiting', 'concurrency-conflict'])('takes %s as a change by somebody', async (code) => {
    await again();
    instead.set(`POST ${PATH}`, () => {
      rows.set(ID, row({ status: 'Confirmed', confirmBy: null }));
      return refused(code);
    });

    await press('Reserve again');

    await seesState('Confirmed');
    expect(panel()).toContain('Somebody has just changed this reservation');
    expect(posts()).toEqual([PATH]);
  });

  it('says that it failed for a refusal it cannot explain', async () => {
    await again();
    instead.set(`POST ${PATH}`, () => refused('period.invalid'));

    await press('Reserve again');

    await sees(() => expect(panel()).toContain('Could not reserve room A 101'));
  });

  it.each([
    ['a lost answer', 0],
    ['a failure of a service', 500],
  ])('sends exactly the same command again after %s', async (_, status) => {
    await again();
    instead.set(`POST ${PATH}`, () => failure(status));
    await press('Reserve again');
    await sees(() => expect(panel()).toContain('Could not reserve room A 101'));
    instead.delete(`POST ${PATH}`);
    await pause();

    await press('Reserve again');

    await seesState('Unconfirmed');
    expect(requests()).toHaveLength(2);
    expect(requests()[1]).toEqual(requests()[0]);
  });

  // Leaving the panel gives the operation up (N9, dismissing): the next press is a new one, on the reservation as read.
  it('makes a new command after the panel was closed', async () => {
    const { router } = await again();
    instead.set(`POST ${PATH}`, () => failure(0));
    await press('Reserve again');
    await sees(() => expect(panel()).toContain('Could not reserve room A 101'));
    instead.delete(`POST ${PATH}`);
    await act(() => router.navigate({ to: '/reservations' }));
    await act(() => router.navigate({ to: '/reservations/$reservationId', params: { reservationId: ID } }));
    await settle();
    await pause();

    await press('Reserve again');

    await seesState('Unconfirmed');
    expect(requests()[1]!.operationId).not.toBe(requests()[0]!.operationId);
    expect(requests()[1]!.newReservationId).not.toBe(requests()[0]!.newReservationId);
  });

  it('makes a new command after a refusal', async () => {
    await again();
    instead.set(`POST ${PATH}`, () => refused('period.invalid'));
    await press('Reserve again');
    await sees(() => expect(panel()).toContain('Could not reserve room A 101'));
    instead.delete(`POST ${PATH}`);
    await pause();

    await press('Reserve again');

    await seesState('Unconfirmed');
    expect(requests()[1]!.operationId).not.toBe(requests()[0]!.operationId);
    expect(requests()[1]!.newReservationId).not.toBe(requests()[0]!.newReservationId);
  });

  // E5: a repetition after a lost answer made a third reservation when the new one was cancelled meanwhile.
  it('opens the cancelled new reservation, and makes no third one, after a lost answer', async () => {
    await again();
    loseTheAnswer();
    await press('Reserve again');
    await sees(() => expect(panel()).toContain('Could not reserve room A 101'));
    const made = requests()[0]!.newReservationId!;
    rows.set(made, { ...rows.get(made)!, status: 'Cancelled', confirmBy: null });
    instead.delete(`POST ${PATH}`);
    await pause();

    await press('Reserve again');

    await seesState('Cancelled');
    expect(window.location.pathname).toBe(`/reservations/${made}`);
    expect(rows.size).toBe(2);
    expect(posts()).toEqual([PATH, PATH]);
  });

  // E3: after a lost answer and a reload nothing connected the two reservations, and the former one stayed.
  it('shows the former reservation as cancelled when the page is reloaded after a lost answer', async () => {
    await again();
    loseTheAnswer();
    await press('Reserve again');
    await sees(() => expect(panel()).toContain('Could not reserve room A 101'));
    cleanup();

    await application();

    await seesState('Cancelled');
    expect(button('Reserve again')).toBeNull();
    expect(rows.size).toBe(2);
    expect(posts()).toEqual([PATH]);
  });

  it('says that it is done when the new reservation cannot be read', async () => {
    await again();
    instead.set(`POST ${PATH}`, () => {
      write(PATH, sent.at(-1)!.body);
      instead.set('GET /reservations/{id}', () => failure(500));
      return { body: {} };
    });

    await press('Reserve again');

    await seesState('Done, but the present state could not be read');
    expect(panel()).not.toContain('Could not load');
    await sees(() => expect(focusedState()).toBe(true));
    await pause();

    await press('Try again');

    // It failed again: the focus stays where the user can try once more.
    await seesState('Done, but the present state could not be read');
    await sees(() => expect(document.activeElement).toBe(button('Try again')));
    // The message is drawn anew and does not take the focus from its button.
    await act(() => new Promise((done) => setTimeout(done, 400)));
    expect(document.activeElement).toBe(button('Try again'));
    instead.delete('GET /reservations/{id}');
    await press('Try again');

    await seesState('Unconfirmed');
    await sees(() => expect(focusedState()).toBe(true));
    expect(posts()).toEqual([PATH]);
  });
});

describe('rights and hotels', () => {
  const chosen = () =>
    screen.getByRole('combobox', { name: /Change hotel/ }).getAttribute('aria-label')!.replace('Change hotel: ', '');
  const choose = async (name: string) => {
    fireEvent.keyDown(screen.getByRole('combobox', { name: /Change hotel/ }), { key: 'Enter' });
    await settle();
    fireEvent.keyDown(screen.getByRole('option', { name }), { key: 'Enter' });
    await settle();
  };
  /** As `anna` has them: what she may do differs between the hotels. */
  const managesOnlyIn = (hotelId: string) =>
    instead.set('GET /reservations/my-rights', () => ({
      body: {
        rights: [
          { permission: 'reservations.read', allHotels: false, hotels: [A, B] },
          { permission: 'reservations.manage', allHotels: false, hotels: [hotelId] },
        ],
      },
    }));

  it('has no actions without the right to manage reservations', async () => {
    managesOnlyIn(B);

    await application();

    await seesState('Unconfirmed');
    expect(button('Confirm reservation')).toBeNull();
    expect(button('Cancel reservation')).toBeNull();
  });

  it('opens a reservation of A while B is chosen: changes to A, and asks for A', async () => {
    localStorage.setItem('nevo-booking.hotel', B);
    managesOnlyIn(A);
    server(row(), row({ reservationId: 'e0000000-0000-0000-0000-000000000002', start: '2099-01-10', end: '2099-01-12' }));
    managesOnlyIn(A);

    await application();

    await seesState('Unconfirmed');
    expect(chosen()).toBe('Hotel A');
    expect(button('Confirm reservation')).toBeTruthy();
    const ofTheRoom = asked.filter((request) => request.includes(`roomId=${ROOM_1}`));
    expect(ofTheRoom.length).toBeGreaterThan(0);
    expect(ofTheRoom.every((request) => request.includes(`hotelId=${A}`))).toBe(true);
  });

  it('closes the panel on a change to B, and changes back to A after "Back"', async () => {
    await application();
    await seesState('Unconfirmed');

    await choose('Hotel B');

    expect([window.location.pathname, chosen()]).toEqual(['/reservations', 'Hotel B']);
    expect(document.body.textContent).not.toContain('A 101');

    window.history.back();
    await settle();
    await settle();

    await seesState('Unconfirmed');
    expect([window.location.pathname, chosen()]).toEqual([`/reservations/${ID}`, 'Hotel A']);
  });
});

describe('a failure that comes after the panel was left', () => {
  const OTHER = 'e0000000-0000-0000-0000-000000000002';
  const two = () => server(row(), row({ reservationId: OTHER, roomId: ROOM_2, roomName: 'A 102' }));
  /** The answer to a request comes when the test says so. */
  const later = (key: string) => {
    let answer!: (reply: { status?: number; body: unknown }) => void;
    instead.set(key, () => new Promise((done) => (answer = done)));
    return async (reply: unknown) => {
      instead.delete(key);
      await act(async () => answer(reply as never));
      await settle();
    };
  };
  const started = async () => {
    two();
    const app = await application();
    await seesState('Unconfirmed');
    await pause();
    return app;
  };
  const CONFIRM = 'Could not confirm the reservationA 101, 5 – 8 Jan 2099';

  it('stands only above the button while the panel is open', async () => {
    await started();
    instead.set('POST /reservations/confirm', () => failure(500));
    await press('Confirm reservation');

    await sees(() => expect(panel()).toContain('Could not confirm the reservation'));
    expect(toldFailures()).toEqual([]);
  });

  it.each([
    ['no answer', failure(0)],
    ['500', failure(500)],
    ['a refusal', refused('hold.expired')],
    ['a change by somebody', refused('concurrency-conflict')],
  ])('is told above the list after another row was opened: %s', async (_, reply) => {
    const { router } = await started();
    const answer = later('POST /reservations/confirm');
    await press('Confirm reservation');
    await act(() => router.navigate({ to: '/reservations/$reservationId', params: { reservationId: OTHER } }));
    await seesState('Unconfirmed');
    const focused = document.activeElement;

    await answer(reply);

    await sees(() => expect(toldFailures()).toEqual([CONFIRM]));
    expect(panel()).not.toContain('Could not confirm');
    expect(panel()).not.toContain('Somebody has just changed');
    expect(location.pathname).toBe(`/reservations/${OTHER}`);
    expect(document.activeElement).toBe(focused);
  });

  it('is told after the cross, also when the same reservation is open again', async () => {
    const { router } = await started();
    const answer = later('POST /reservations/confirm');
    await press('Confirm reservation');
    await press('Close');
    await sees(() => expect(location.pathname).toBe('/reservations'));
    await act(() => router.navigate({ to: '/reservations/$reservationId', params: { reservationId: ID } }));
    await seesState('Unconfirmed');

    await answer(failure(500));

    await sees(() => expect(toldFailures()).toEqual([CONFIRM]));
    expect(panel()).not.toContain('Could not confirm');
  });

  it('tells nothing about an action that is done', async () => {
    const { router } = await started();
    const answer = later('POST /reservations/confirm');
    await press('Confirm reservation');
    await act(() => router.navigate({ to: '/reservations' }));

    await answer({ body: {} });

    expect(toldFailures()).toEqual([]);
  });

  it('is told when the panel is left while the state is read after a refusal', async () => {
    const { router } = await started();
    let finish!: (reply: unknown) => Promise<void>;
    instead.set('POST /reservations/confirm', () => {
      finish = later('GET /reservations/{id}');
      return refused('hold.expired');
    });
    await press('Confirm reservation');
    await act(() => router.navigate({ to: '/reservations' }));

    await finish({ body: ranOut() });

    await sees(() => expect(toldFailures()).toEqual([CONFIRM]));
  });

  it('names the action of the pressed button', async () => {
    const { router } = await started();
    const answer = later('POST /reservations/cancel');
    await cancel();
    await act(() => router.navigate({ to: '/reservations' }));

    await answer(failure(500));

    await sees(() => expect(toldFailures()).toEqual(['Could not cancel the reservationA 101, 5 – 8 Jan 2099']));
  });

  it('says that "Reserve again" failed, and opens nothing', async () => {
    server(ranOut());
    const { router } = await application();
    await seesState('Time ran out');
    await sees(() => expect(button('Reserve again')).toBeTruthy());
    await pause();
    const answer = later('POST /reservations/reserve-again');
    await press('Reserve again');
    await act(() => router.navigate({ to: '/reservations' }));

    await answer(failure(500));

    await sees(() => expect(toldFailures()).toEqual(['Could not reserve room A 101A 101, 5 – 8 Jan 2099']));
    expect(location.pathname).toBe('/reservations');
  });
});
