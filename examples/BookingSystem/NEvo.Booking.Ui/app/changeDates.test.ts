// @vitest-environment jsdom
/** Changing stay dates, confirming or keeping them, and cross-hotel rights in the whole application. */
import { focusManager } from '@tanstack/react-query';
import { act, cleanup, fireEvent, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, vi } from 'vitest';

import {
  A,
  B,
  it,
  open,
  replyWith,
  ROOM_1,
  ROOM_OF_B,
  settle,
  toldFailures,
  wideWindow,
  type Reply,
} from '../test-support/application';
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

const ID = 'e0000000-0000-0000-0000-000000000007';
const ID_B = 'e0000000-0000-0000-0000-00000000000b';
const soon = () => new Date(Date.now() + 10 * 60_000).toISOString();
const past = () => new Date(Date.now() - 60_000).toISOString();

interface Proposal {
  start: string;
  end: string;
  confirmBy: string;
}

interface Row {
  version: string;
  reservationId: string;
  hotelId: string;
  roomId: string;
  roomName: string;
  start: string;
  end: string;
  status: 'Pending' | 'Confirmed' | 'Cancelled';
  confirmBy: string | null;
  proposal: Proposal | null;
}

const confirmed = (changes: Partial<Row> = {}): Row => ({
  version: '12345678901234567890123456789012',
  reservationId: ID,
  hotelId: A,
  roomId: ROOM_1,
  roomName: 'A 101',
  start: '2099-01-10',
  end: '2099-01-13',
  status: 'Confirmed',
  confirmBy: null,
  proposal: null,
  ...changes,
});

const withProposal = (confirmBy = soon(), changes: Partial<Row> = {}) =>
  confirmed({ proposal: { start: '2099-01-13', end: '2099-01-16', confirmBy }, ...changes });

let rows: Map<string, Row>;
let sent: { path: string; body: Record<string, string> }[];
let asked: string[];
let freeFor: (start: string, end: string) => string[];
let instead: Map<string, (url: URL, body?: Record<string, string>) => Reply | undefined>;

const refused = (nevoCode: string) => ({ status: 409, body: { nevoCode } });
const failure = (status: number) => ({ status, body: {} });

let versionSeq = 1;
const nextVersion = () => `v-${++versionSeq}`;

function applyWrite(path: string, body: Record<string, string>) {
  const id = body.reservationId!;
  const current = rows.get(id);
  if (!current) return undefined;
  const version = nextVersion();
  if (path === '/reservations/change-period') {
    rows.set(id, { ...current, version, proposal: { start: body.start!, end: body.end!, confirmBy: soon() } });
  } else if (path === '/reservations/withdraw-change') {
    rows.set(id, { ...current, version, proposal: null });
  } else if (path === '/reservations/confirm') {
    rows.set(
      id,
      current.proposal
        ? { ...current, version, start: current.proposal.start, end: current.proposal.end, status: 'Confirmed', confirmBy: null, proposal: null }
        : { ...current, version, status: 'Confirmed', confirmBy: null },
    );
  } else if (path === '/reservations/cancel') {
    rows.set(id, { ...current, version, status: 'Cancelled', confirmBy: null, proposal: null });
  }
  return version;
}

function overlaps(start: string, end: string, a: string, b: string) {
  return start < b && end > a;
}

function defaultFreeFor(start: string, end: string): string[] {
  const now = Date.now();
  const held = new Set<string>();
  for (const one of rows.values()) {
    if (one.status === 'Cancelled') continue;
    const ownActive = one.status === 'Confirmed' || (one.confirmBy !== null && Date.parse(one.confirmBy) > now);
    if (ownActive && overlaps(start, end, one.start, one.end)) held.add(one.roomId);
    if (one.proposal && Date.parse(one.proposal.confirmBy) > now && overlaps(start, end, one.proposal.start, one.proposal.end)) {
      held.add(one.roomId);
    }
  }
  return [ROOM_1, ROOM_OF_B].filter((id) => !held.has(id));
}

let doneOps: Map<string, string>;

function server(...held: Row[]) {
  rows = new Map((held.length ? held : [confirmed()]).map((one) => [one.reservationId, one]));
  sent = [];
  asked = [];
  doneOps = new Map();
  freeFor = defaultFreeFor;
  instead = new Map();
  replyWith((url, request) => {
    const path = url.pathname.replace('/api', '');
    const one = /^\/reservations\/([0-9a-f-]{36})$/.exec(path)?.[1];
    const key = `${request.method} ${one ? '/reservations/{id}' : path}`;
    asked.push(`${key}${url.search}`);
    if (request.method === 'POST') {
      sent.push({ path, body: request.body as Record<string, string> });
    }
    const other = instead.get(key)?.(url, request.body as Record<string, string> | undefined);
    if (other) {
      return other;
    }
    if (request.method === 'POST') {
      const body = request.body as Record<string, string>;
      if (body.operationId && doneOps.has(body.operationId)) {
        return { body: { version: doneOps.get(body.operationId) } };
      }
      const current = rows.get(body.reservationId!);
      if (!current) {
        return failure(404);
      }
      if (body.version && body.version !== current.version) {
        return refused('concurrency-conflict');
      }
      const version = applyWrite(path, body);
      if (body.operationId && version) {
        doneOps.set(body.operationId, version);
      }
      return { body: { version } };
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
          (query.get('view') !== 'Waiting' || each.status === 'Pending' || each.proposal !== null) &&
          (!query.get('roomId') || each.roomId === query.get('roomId')),
      );
      return { body: { items, total: items.length } };
    }
    if (path === '/availability/free-rooms') {
      const items = freeFor(url.searchParams.get('start') ?? '', url.searchParams.get('end') ?? '').map((roomId) => ({
        roomId,
        hotelId: url.searchParams.get('hotelId'),
      }));
      return { body: { items, total: items.length } };
    }
    return undefined;
  });
}

const application = (address = `/reservations/${ID}`) => open(address, createBookingRouter);
const sees = (check: () => void) => vi.waitFor(check, { timeout: 3000 });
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
const pause = () => act(() => new Promise((done) => setTimeout(done, 800)));

const OPEN_PANEL = '[data-workspace-surface="secondary"]:not([inert])';
const calendarCell = (label: string) =>
  [...document.querySelectorAll<HTMLElement>(`${OPEN_PANEL} [role=gridcell] [role=button]`)].find((one) =>
    new RegExp(`(^|, )\\w+day, ${label} 2099($| selected|,)`).test(one.getAttribute('aria-label')!),
  )!;

/**
 * Nevo UI gives a step that opens the focus in an animation frame, which can come after its calendar is drawn, and a
 * calendar that loses the focus forgets the arrival. Where the focus is does not tell that the frame has run, as others
 * move it into the panel too. Frames run in the order they were asked for, so the first press waits for one of its own.
 */
const pickDays = async (arrival: string, departure: string) => {
  await sees(() => expect(calendarCell(arrival)).toBeTruthy());
  // The effects of the drawn calendar ask for their frames first.
  await act(async () => {});
  await act(() => new Promise((done) => requestAnimationFrame(done)));
  await act(async () => void fireEvent.click(calendarCell(arrival)));
  await sees(() => expect(panel()).toContain('Now choose the day of departure.'));
  await act(async () => void fireEvent.click(calendarCell(departure)));
  await settle();
};

describe('proposing new dates', () => {
  it('checks chosen days, holds new dates, and returns to the reservation panel with both periods', async () => {
    await application(`/reservations/${ID}/dates`);
    await sees(() => expect(panel()).toContain('Choose the day of arrival.'));
    expect(button('Hold new dates')).toHaveProperty('disabled', true);

    await pickDays('13 January', '16 January');
    await sees(() => expect(panel()).toContain('the room is free'));
    expect(button('Hold new dates')).toHaveProperty('disabled', false);

    asked = [];
    await press('Hold new dates');

    await seesState('New dates unconfirmed');
    expect(location.pathname).toBe(`/reservations/${ID}`);
    // AC7: sends directly with version, without a preliminary GET.
    expect(asked[0]).toBe('POST /reservations/change-period');
    expect(sent).toEqual([
      { path: '/reservations/change-period', body: { operationId: expect.stringMatching(/^[a-f0-9]{8}-[a-f0-9]{4}-7/), version: confirmed().version, hotelId: A, reservationId: ID, start: '2099-01-13', end: '2099-01-16' } },
    ]);
    expect(panel()).toContain('After the confirmation these days will be free again.');
    expect(button('Confirm new dates')).toBeTruthy();
    expect(button('Keep present dates')).toBeTruthy();
  });

  it('ignores a late availability check when other days are chosen while it runs', async () => {
    let resolveFirst!: (reply: { status?: number; body: unknown }) => void;
    instead.set('GET /availability/free-rooms', (url) => {
      if (url.searchParams.get('start') === '2099-01-13') {
        return new Promise((done) => {
          resolveFirst = done;
        });
      }
      return { body: { items: [], total: 0 } };
    });

    await application(`/reservations/${ID}/dates`);
    await sees(() => expect(panel()).toContain('Choose the day of arrival.'));

    await pickDays('13 January', '16 January');
    await sees(() => expect(panel()).toContain('Checking whether the room is free.'));

    // Choose other days before the first answer arrives.
    await pickDays('17 January', '19 January');
    await sees(() => expect(panel()).toContain('the room is not available'));
    expect(button('Hold new dates')).toHaveProperty('disabled', true);

    // Late "free" answer for 13-16 January must not override the present choice (17-19 January).
    await act(async () => resolveFirst({ body: { items: [{ roomId: ROOM_1, hotelId: A }], total: 1 } }));
    await settle();
    expect(panel()).toContain('the room is not available');
    expect(button('Hold new dates')).toHaveProperty('disabled', true);
  });

  it('retries a failed availability check with chosen days intact', async () => {
    let fail = true;
    instead.set('GET /availability/free-rooms', () => (fail ? failure(500) : undefined));

    await application(`/reservations/${ID}/dates`);
    await sees(() => expect(panel()).toContain('Choose the day of arrival.'));

    await pickDays('13 January', '16 January');
    await sees(() => expect(panel()).toContain('It cannot be checked now whether the room is free'));
    expect(button('Hold new dates')).toHaveProperty('disabled', true);

    fail = false;
    await press('Try again');
    await sees(() => expect(panel()).toContain('the room is free'));
    expect(button('Hold new dates')).toHaveProperty('disabled', false);
  });

  it.each([
    ['room.not-available', 'the room is not available'],
    ['reservation.period-not-in-future', 'The earliest possible arrival'],
  ])('stays on Change dates with days kept after %s', async (code, expectedText) => {
    await application(`/reservations/${ID}/dates`);
    await sees(() => expect(panel()).toContain('Choose the day of arrival.'));
    await pickDays('13 January', '16 January');
    await sees(() => expect(button('Hold new dates')).toHaveProperty('disabled', false));

    instead.set('POST /reservations/change-period', () => refused(code));
    await press('Hold new dates');

    await sees(() => expect(panel()).toContain(expectedText));
    expect(location.pathname).toBe(`/reservations/${ID}/dates`);
    expect(button('Hold new dates')).toHaveProperty('disabled', true);
  });

  it('shows access lost on 403 when holding new dates', async () => {
    await application(`/reservations/${ID}/dates`);
    await sees(() => expect(panel()).toContain('Choose the day of arrival.'));
    await pickDays('13 January', '16 January');
    await sees(() => expect(button('Hold new dates')).toHaveProperty('disabled', false));

    instead.set('POST /reservations/change-period', () => failure(403));
    await press('Hold new dates');

    await sees(() => expect(panel()).toContain('You no longer have access to this'));
    expect(location.pathname).toBe(`/reservations/${ID}/dates`);
  });

  it('replays the exact proposal after a lost answer, even when Availability shows the room held', async () => {
    await application(`/reservations/${ID}/dates`);
    await sees(() => expect(panel()).toContain('Choose the day of arrival.'));
    await pickDays('13 January', '16 January');
    await sees(() => expect(button('Hold new dates')).toHaveProperty('disabled', false));

    asked = [];
    instead.set('POST /reservations/change-period', (_url, body) => {
      applyWrite('/reservations/change-period', body!);
      return failure(500);
    });
    await press('Hold new dates');
    await sees(() => expect(panel()).toContain('Could not hold the new dates'));
    expect(location.pathname).toBe(`/reservations/${ID}/dates`);
    expect(panel()).not.toContain('the room is not available');
    expect(button('Hold new dates')).toHaveProperty('disabled', false);
    // Lists refresh so the held proposal appears in Waiting, without re-querying free rooms.
    expect(asked.some((request) => request.includes('view=Waiting'))).toBe(true);
    expect(asked.some((request) => request.includes('/availability/free-rooms'))).toBe(false);

    instead.delete('POST /reservations/change-period');
    await pause();
    await press('Hold new dates');

    await seesState('New dates unconfirmed');
    expect(sent).toEqual([sent[0], sent[0]]);
  });

  it.each(['a press', 'a reading in the background'])(
    'keeps other days chosen after a lost answer, and shows the proposal that exists, at %s (K8, N6, T18)',
    async (how) => {
      await application(`/reservations/${ID}/dates`);
      await sees(() => expect(panel()).toContain('Choose the day of arrival.'));
      await pickDays('13 January', '16 January');
      await sees(() => expect(button('Hold new dates')).toHaveProperty('disabled', false));

      instead.set('POST /reservations/change-period', (_url, body) => {
        const version = applyWrite('/reservations/change-period', body!);
        if (body?.operationId && version) {
          doneOps.set(body.operationId, version);
        }
        return failure(500);
      });
      await press('Hold new dates');
      await sees(() => expect(panel()).toContain('Could not hold the new dates'));

      instead.delete('POST /reservations/change-period');
      await pickDays('17 January', '19 January');
      await sees(() => expect(button('Hold new dates')).toHaveProperty('disabled', false));
      if (how === 'a press') {
        await pause();
        await press('Hold new dates');
      } else {
        act(() => focusManager.setFocused(undefined));
        act(() => focusManager.setFocused(true));
        await settle();
      }

      await sees(() => expect(panel()).toContain('New dates cannot be sent now'));
      expect(location.pathname).toBe(`/reservations/${ID}/dates`);
      expect(panel()).toContain('13\u2009–\u200916 Jan 2099');
      expect(panel()).toContain('Chosen days17\u2009–\u200919 Jan 2099, 2 nights');
      expect(panel()).not.toContain('Could not hold the new dates');
      if (how === 'a press') {
        // K8 / AC7: other days send a new operation with the old version, refused as concurrency-conflict.
        expect(posts()).toEqual(['/reservations/change-period', '/reservations/change-period']);
        expect(sent[1]!.body.operationId).not.toBe(sent[0]!.body.operationId);
      } else {
        expect(posts()).toEqual(['/reservations/change-period']);
      }
    },
  );

  it('does not infer success from a background read after a lost answer, and settles only on replay (N3)', async () => {
    await application(`/reservations/${ID}/dates`);
    await sees(() => expect(panel()).toContain('Choose the day of arrival.'));
    await pickDays('13 January', '16 January');
    await sees(() => expect(button('Hold new dates')).toHaveProperty('disabled', false));

    instead.set('POST /reservations/change-period', (_url, body) => {
      const version = applyWrite('/reservations/change-period', body!);
      if (body?.operationId && version) {
        doneOps.set(body.operationId, version);
      }
      return failure(500);
    });
    await press('Hold new dates');
    await sees(() => expect(panel()).toContain('Could not hold the new dates'));

    instead.delete('POST /reservations/change-period');
    act(() => focusManager.setFocused(true));
    await settle();

    // N3: background read does not infer success or close the step; RecoveryNotice offers Try again.
    expect(location.pathname).toBe(`/reservations/${ID}/dates`);
    await sees(() => expect(panel()).toContain('We do not know whether “Hold new dates” was done'));

    await press('Try again');

    await seesState('New dates unconfirmed');
    expect(location.pathname).toBe(`/reservations/${ID}`);
    expect(sent).toHaveLength(2);
    expect(sent[1]).toEqual(sent[0]);
  });

  it('ignores a refusal for earlier sent days when other days were chosen meanwhile', async () => {
    let resolveHold!: (reply: { status?: number; body: unknown }) => void;
    instead.set('POST /reservations/change-period', () => new Promise((done) => {
      resolveHold = done;
    }));

    await application(`/reservations/${ID}/dates`);
    await sees(() => expect(panel()).toContain('Choose the day of arrival.'));
    await pickDays('13 January', '16 January');
    await sees(() => expect(button('Hold new dates')).toHaveProperty('disabled', false));
    await pause();

    await press('Hold new dates');

    // Choose other days while the first hold is still in flight.
    await pickDays('17 January', '19 January');
    await sees(() => expect(panel()).toContain('17\u2009–\u200919 Jan 2099, 2 nights: the room is free'));

    await act(async () => resolveHold(refused('room.not-available')));
    await settle();

    expect(panel()).toContain('17\u2009–\u200919 Jan 2099, 2 nights: the room is free');
    expect(panel()).not.toContain('the room is not available');
    expect(button('Hold new dates')).toHaveProperty('disabled', false);
  });

  it('focuses the state block when Try again succeeds after an unread hold', async () => {
    await application(`/reservations/${ID}/dates`);
    await sees(() => expect(panel()).toContain('Choose the day of arrival.'));
    await pickDays('13 January', '16 January');
    await sees(() => expect(button('Hold new dates')).toHaveProperty('disabled', false));

    instead.set('GET /reservations/{id}', () => failure(500));
    await press('Hold new dates');

    await sees(() => expect(panel()).toContain('Done, but the present state could not be read'));
    instead.delete('GET /reservations/{id}');
    await press('Try again');

    await seesState('New dates unconfirmed');
    expect(focusedState()).toBe(true);
  });

  it('returns to the list on a single browser Back after Hold new dates opened from the panel', async () => {
    const { router } = await application('/reservations');
    await sees(() => expect(screen.getByRole('button', { name: /A 101/ })).toBeTruthy());
    fireEvent.click(screen.getByRole('button', { name: /A 101/ }), { detail: 1 });
    await settle();
    await seesState('Confirmed');
    await pause();

    await press('Change dates');
    await sees(() => expect(location.pathname).toBe(`/reservations/${ID}/dates`));
    await pickDays('13 January', '16 January');
    await sees(() => expect(button('Hold new dates')).toHaveProperty('disabled', false));
    await pause();

    await press('Hold new dates');
    await seesState('New dates unconfirmed');
    await sees(() => expect(location.pathname).toBe(`/reservations/${ID}`));
    await sees(() => expect(focusedState()).toBe(true));

    router.history.back();
    await sees(() => expect(location.pathname).toBe('/reservations'));
  }, 15000);

  it('delivers the unread state and the focus when Change dates is opened from the panel', async () => {
    await application(`/reservations/${ID}`);
    await seesState('Confirmed');
    await pause();
    await press('Change dates');
    await sees(() => expect(location.pathname).toBe(`/reservations/${ID}/dates`));
    await pickDays('13 January', '16 January');
    await sees(() => expect(button('Hold new dates')).toHaveProperty('disabled', false));
    instead.set('GET /reservations/{id}', () => failure(500));
    await pause();
    await press('Hold new dates');
    await sees(() => expect(panel()).toContain('Done, but the present state could not be read'));
    instead.delete('GET /reservations/{id}');
    await press('Try again');
    await seesState('New dates unconfirmed');
    expect(focusedState()).toBe(true);
  }, 20000);

  it('opens a new reservation for the next nights with the same room', async () => {
    await application(`/reservations/${ID}/dates`);
    await sees(() => expect(button('Reserve the next nights')).toBeTruthy());

    await press('Reserve the next nights');

    await sees(() => expect(location.pathname).toBe('/reservations/new'));
    expect(location.search).toContain('arrival=2099-01-13');
    expect(location.search).toContain('departure=2099-01-14');
    expect(location.search).toContain(`sameRoom=${ROOM_1}`);
  });
});

describe('new dates while the reservation changes (R18, AC4, N6)', () => {
  const CHANGED = 'Somebody has just changed this reservation';
  const CHOSEN = '13\u2009–\u200916 Jan 2099, 3 nights';
  const held = () => button('Hold new dates') as HTMLButtonElement;
  const chosen = async (address = `/reservations/${ID}/dates`) => {
    await application(address);
    await sees(() => expect(panel()).toContain('Choose the day of arrival.'));
    await pickDays('13 January', '16 January');
    await sees(() => expect(held().disabled).toBe(false));
  };
  /** A colleague saves, and the user comes back to the window. */
  const colleague = async (row: Row) => {
    rows.set(ID, { ...row, version: nextVersion() });
    act(() => focusManager.setFocused(undefined));
    act(() => focusManager.setFocused(true));
    await settle();
  };

  it('keeps the days, checks them again and sends them only after a new confirmation (T20)', async () => {
    await chosen();
    asked = [];

    await colleague(confirmed({ start: '2099-01-09' }));

    await sees(() => expect(panel()).toContain('Check your days and confirm again.'));
    expect(panel()).toContain(CHANGED);
    expect(panel()).toContain('Now 9\u2009–\u200913 Jan 2099');
    await sees(() => expect(panel()).toContain(`${CHOSEN}: the room is free`));
    expect(asked.some((request) => request.includes('/availability/free-rooms'))).toBe(true);
    expect(posts()).toEqual([]);

    await pause();
    await press('Hold new dates');

    await seesState('New dates unconfirmed');
    expect(sent).toEqual([
      { path: '/reservations/change-period', body: { operationId: expect.any(String), version: expect.stringMatching(/^v-/), hotelId: A, reservationId: ID, start: '2099-01-13', end: '2099-01-16' } },
    ]);
  });

  it('marks days that no longer fit and does not send them (N6)', async () => {
    await chosen();

    await colleague(confirmed({ start: '2099-01-13', end: '2099-01-14' }));

    await sees(() => expect(panel()).toContain('Your days no longer fit. Choose other days.'));
    expect(panel()).toContain(`${CHOSEN}: the room is not available`);
    expect(held().disabled).toBe(true);
  });

  it('says that the days no longer fit when Availability does not find the room free', async () => {
    await chosen();
    freeFor = () => [];

    await colleague(confirmed({ start: '2099-01-09' }));

    await sees(() => expect(panel()).toContain('Your days no longer fit. Choose other days.'));
    expect(panel()).not.toContain('Check your days and confirm again.');
    expect(held().disabled).toBe(true);
  });

  it('reads the lists and the free rooms once after a press that finds a change', async () => {
    await chosen();
    rows.set(ID, confirmed({ start: '2099-01-09', version: nextVersion() }));
    asked = [];

    await press('Hold new dates');
    await sees(() => expect(panel()).toContain('Check your days and confirm again.'));
    await sees(() => expect(held().disabled).toBe(false));
    await settle();

    const reads = (part: string) => asked.filter((request) => request.includes(part)).length;
    expect(reads('/availability/free-rooms')).toBe(1);
    expect(reads('view=Waiting')).toBe(1);
    expect(reads(`roomId=${ROOM_1}`)).toBe(1);
  });

  it('keeps the days while a proposal of a colleague waits, and offers them again after it (T21, S5)', async () => {
    await chosen();

    await colleague(confirmed({ proposal: { start: '2099-01-20', end: '2099-01-22', confirmBy: soon() } }));

    await sees(() => expect(panel()).toContain('New dates cannot be sent now'));
    expect(panel()).toContain('20\u2009–\u200922 Jan 2099');
    expect(panel()).toContain(`Chosen days${CHOSEN}`);
    expect(panel()).toContain('The days you chose are still here.');
    expect(held().disabled).toBe(true);
    expect(location.pathname).toBe(`/reservations/${ID}/dates`);

    await colleague(confirmed());

    await sees(() => expect(panel()).toContain('Check your days and confirm again.'));
    await sees(() => expect(held().disabled).toBe(false));
    expect(posts()).toEqual([]);
  });

  it('checks the days again when the waiting proposal runs out (N6)', async () => {
    await chosen();
    await colleague(
      confirmed({
        proposal: { start: '2099-01-20', end: '2099-01-22', confirmBy: new Date(Date.now() + 900).toISOString() },
      }),
    );
    await sees(() => expect(panel()).toContain('New dates cannot be sent now'));
    asked = [];

    await sees(() => expect(panel()).toContain('Check your days and confirm again.'));
    await sees(() => expect(held().disabled).toBe(false));
    expect(asked.some((request) => request.includes('/availability/free-rooms'))).toBe(true);
  });

  it.each(['reading', 'concurrency-conflict', 'reservation.cancelled'] as const)(
    'stays with the reason and the days when the reservation was cancelled (T22, %s)',
    async (mode) => {
      await chosen();
      const cancelled = confirmed({ status: 'Cancelled', version: nextVersion() });
      if (mode === 'reading') {
        await colleague(cancelled);
      } else {
        instead.set('POST /reservations/change-period', () => {
          rows.set(ID, cancelled);
          return refused(mode);
        });
        await press('Hold new dates');
      }

      await sees(() => expect(panel()).toContain('New dates can no longer be chosen'));
      expect(panel()).toContain('The reservation was cancelled. The days you chose are still here.');
      expect(panel()).toContain(`Chosen days${CHOSEN}`);
      expect(held().disabled).toBe(true);
      expect(location.pathname).toBe(`/reservations/${ID}/dates`);
      expect(posts()).toEqual(mode === 'reading' ? [] : ['/reservations/change-period']);
    },
  );

  it('says that somebody changed it after a conflict, also when the reading shows nothing new (B4)', async () => {
    await chosen();
    instead.set('POST /reservations/change-period', () => refused('concurrency-conflict'));

    await press('Hold new dates');

    await sees(() => expect(panel()).toContain(CHANGED));
    await sees(() => expect(held().disabled).toBe(false));
    expect(posts()).toEqual(['/reservations/change-period']);
  });

  it('stays and says why when the time to confirm runs out (N6)', async () => {
    server(confirmed({ status: 'Pending', confirmBy: new Date(Date.now() + 2500).toISOString() }));
    await chosen();

    await sees(() => expect(panel()).toContain('The time to confirm the reservation has run out.'));
    expect(panel()).toContain(`Chosen days${CHOSEN}`);
    expect(panel()).not.toContain(CHANGED);
    expect(held().disabled).toBe(true);
    expect(location.pathname).toBe(`/reservations/${ID}/dates`);
  }, 15_000);

  it('takes the word of the server that the time is over, also when the clock here is behind', async () => {
    server(confirmed({ status: 'Pending', confirmBy: soon() }));
    await chosen();
    instead.set('POST /reservations/change-period', () => refused('hold.expired'));

    await press('Hold new dates');

    await sees(() => expect(panel()).toContain('The time to confirm the reservation has run out.'));
    expect(panel()).not.toContain('Could not hold the new dates');
    expect(held().disabled).toBe(true);
  });

  it('keeps the focus on the present state when the calendar goes without a press', async () => {
    await chosen();
    act(() => calendarCell('16 January').focus());

    await colleague(confirmed({ status: 'Cancelled' }));

    await sees(() => expect(focusedState()).toBe(true));
  });

  it('goes back once to the list after a change seen in a step opened from the panel', async () => {
    const { router } = await application('/reservations');
    await sees(() => expect(screen.getByRole('button', { name: /A 101/ })).toBeTruthy());
    fireEvent.click(screen.getByRole('button', { name: /A 101/ }), { detail: 1 });
    await settle();
    await pause();
    await press('Change dates');
    await sees(() => expect(location.pathname).toBe(`/reservations/${ID}/dates`));
    await pickDays('13 January', '16 January');
    await colleague(confirmed({ start: '2099-01-09' }));
    await sees(() => expect(held().disabled).toBe(false));
    await pause();

    await press('Hold new dates');
    await seesState('New dates unconfirmed');
    expect(panel()).not.toContain(CHANGED);

    router.history.back();
    await sees(() => expect(location.pathname).toBe('/reservations'));
  }, 15_000);

  it.each([
    ['cancelled', confirmed({ status: 'Cancelled' }), 'The reservation was cancelled.'],
    ['ended', confirmed({ start: '2020-01-01', end: '2020-01-03' }), 'The stay has ended.'],
    ['expired hold', confirmed({ status: 'Pending', confirmBy: past() }), 'The time to confirm the reservation has run out.'],
    ['active proposal', withProposal(soon()), 'Another change of dates waits for a confirmation.'],
  ])('says why when opened by its address while new dates are not possible (K11, %s)', async (_, initial, why) => {
    server(initial);

    await application(`/reservations/${ID}/dates`);

    await sees(() => expect(panel()).toContain(why));
    expect(location.pathname).toBe(`/reservations/${ID}/dates`);
    expect(panel()).not.toContain(CHANGED);
    expect(panel()).not.toContain('Chosen days');
    expect(panel()).not.toContain('Choose the day of arrival.');
    expect(held().disabled).toBe(true);
    expect(posts()).toEqual([]);
  });
});

describe('confirming and withdrawing new dates', () => {
  it('confirms new dates, updates the stay, notifies, and moves focus to state', async () => {
    server(withProposal());
    await application();
    await seesState('New dates unconfirmed');
    await pause();
    asked = [];

    await press('Confirm new dates');

    await seesState('Confirmed');
    expect(asked[0]).toBe('POST /reservations/confirm');
    expect(posts()).toEqual(['/reservations/confirm']);
    expect(focusedState()).toBe(true);
    expect(document.body.textContent).toContain('New dates confirmed');
    expect(panel()).toContain('13 January');
  });

  it('keeps present dates by withdrawing the proposal, notifies, and moves focus to state', async () => {
    server(withProposal());
    await application();
    await seesState('New dates unconfirmed');
    await pause();
    asked = [];

    await press('Keep present dates');

    await seesState('Confirmed');
    expect(asked[0]).toBe('POST /reservations/withdraw-change');
    expect(posts()).toEqual(['/reservations/withdraw-change']);
    expect(focusedState()).toBe(true);
    expect(document.body.textContent).toContain('The present dates stay');
    expect(panel()).toContain('10 January');
  });

  it('says that present dates are not confirmed either for an unconfirmed reservation with a proposal', async () => {
    server(withProposal(soon(), { status: 'Pending', confirmBy: soon() }));
    await application();
    await seesState('New dates unconfirmed');

    expect(panel()).toContain('The present dates are not confirmed either.');
  });

  it('never confirms new dates the user has not seen (example 6 / 19)', async () => {
    server(withProposal());
    await application();
    await seesState('New dates unconfirmed');

    // Colleague changed the proposal to different dates (new version -> backend refuses with concurrency-conflict).
    rows.set(ID, confirmed({ version: nextVersion(), proposal: { start: '2099-01-20', end: '2099-01-22', confirmBy: soon() } }));

    await press('Confirm new dates');

    await sees(() => expect(panel()).toContain('Somebody has just changed this reservation'));
    expect(posts()).toEqual(['/reservations/confirm']);
    expect(panel()).toContain('20\u2009–\u200922 Jan 2099');
  });

  it('transitions to expired proposal when hold.expired is returned on Confirm new dates', async () => {
    server(withProposal());
    await application();
    await seesState('New dates unconfirmed');
    instead.set('POST /reservations/confirm', () => refused('hold.expired'));
    await pause();

    await press('Confirm new dates');

    await seesState('Time for the new dates ran out');
    expect(button('Choose new dates')).toBeTruthy();
    expect(button('Keep present dates')).toBeTruthy();
  });

  it('replays the same withdrawal after a lost answer', async () => {
    server(withProposal());
    await application();
    await seesState('New dates unconfirmed');
    instead.set('POST /reservations/withdraw-change', (_url, body) => {
      applyWrite('/reservations/withdraw-change', body!);
      return failure(500);
    });

    await press('Keep present dates');
    await sees(() => expect(panel()).toContain('Could not change the reservation'));

    instead.delete('POST /reservations/withdraw-change');
    await pause();
    await press('Keep present dates');

    await seesState('Confirmed');
    expect(sent).toEqual([sent[0], sent[0]]);
  });

  it('offers Try to confirm when an expired proposal is not free, and Try again when unchecked', async () => {
    server(withProposal(past()));
    freeFor = () => [];
    await application();
    await seesState('Time for the new dates ran out');
    expect(panel()).toContain('The room is no longer free in these dates.');
    expect(button('Try to confirm')).toBeTruthy();
    expect(button('Keep present dates')).toBeTruthy();

    cleanup();
    server(withProposal(past()));
    instead.set('GET /availability/free-rooms', () => failure(500));
    await application();
    await seesState('Time for the new dates ran out');
    expect(panel()).toContain('Whether the room is still free cannot be checked now.');
    expect(button('Try again')).toBeTruthy();
    expect(button('Keep present dates')).toBeTruthy();
  });

  it('disables Change dates and Choose new dates when the room is out of use', async () => {
    const inactiveRoom = () => ({
      body: { items: [{ roomId: ROOM_1, hotelId: A, name: 'A 101', capacity: 2, status: 'Inactive' }], total: 1 },
    });
    server(withProposal(past()));
    instead.set('GET /room-management/rooms', inactiveRoom);
    await application();
    await seesState('Time for the new dates ran out');
    expect(button('Choose new dates')).toHaveProperty('disabled', true);
    expect(panel()).toContain('The room is out of use.');
    expect(button('Keep present dates')).toHaveProperty('disabled', false);
  });
});

describe('cross-hotel address for Change dates', () => {
  const chosenHotel = () =>
    screen.getByRole('combobox', { name: /Change hotel/ }).getAttribute('aria-label')!.replace('Change hotel: ', '');

  it('switches to the hotel of the reservation and opens Change dates when the user has the right there', async () => {
    server(confirmed({ reservationId: ID_B, hotelId: B, roomId: ROOM_OF_B, roomName: 'B 201' }));

    await application(`/reservations/${ID_B}/dates`);

    await sees(() => expect(chosenHotel()).toBe('Hotel B'));
    await sees(() => expect(panel()).toContain('B 201'));
    expect(panel()).toContain('Choose the day of arrival.');
    expect(location.pathname).toBe(`/reservations/${ID_B}/dates`);
  });

  it('switches to the hotel of the reservation and redirects away when reservations.manage is missing there', async () => {
    server(confirmed({ reservationId: ID_B, hotelId: B, roomId: ROOM_OF_B, roomName: 'B 201' }));
    instead.set('GET /reservations/my-rights', () => ({
      body: {
        rights: [
          { permission: 'reservations.read', allHotels: false, hotels: [A, B] },
          { permission: 'reservations.manage', allHotels: false, hotels: [A] },
        ],
      },
    }));

    await application(`/reservations/${ID_B}/dates`);

    await sees(() => expect(chosenHotel()).toBe('Hotel B'));
    await sees(() => expect(location.pathname).toBe('/reservations'));
  });
});

describe('holding new dates that fails after the step was left', () => {
  const TOLD = 'Could not hold the new datesA 101, 10 – 13 Jan 2099';
  const pressed = async (status = 500) => {
    const app = await application(`/reservations/${ID}`);
    await sees(() => expect(button('Change dates')).toBeTruthy());
    await press('Change dates');
    await sees(() => expect(panel()).toContain('Choose the day of arrival.'));
    await pickDays('13 January', '16 January');
    await sees(() => expect(button('Hold new dates')).toHaveProperty('disabled', false));
    let answer!: () => void;
    instead.set('POST /reservations/change-period', () => new Promise((done) => (answer = () => done(failure(status)))));
    await pause();
    await press('Hold new dates');
    return {
      ...app,
      answer: async () => {
        await act(async () => answer());
        await settle();
      },
    };
  };

  it('stands only above the button while the step is open', async () => {
    const { answer } = await pressed();

    await answer();

    await sees(() => expect(panel()).toContain('Could not hold the new dates'));
    expect(toldFailures()).toEqual([]);
  });

  it('tells nothing about dates that were held after the arrow', async () => {
    const { answer } = await pressed(200);
    await press('Back: Reservation');

    await answer();

    expect(toldFailures()).toEqual([]);
  });

  it('is told after the arrow', async () => {
    const { answer } = await pressed();
    await press('Back: Reservation');
    await sees(() => expect(location.pathname).toBe(`/reservations/${ID}`));

    await answer();

    await sees(() => expect(toldFailures()).toEqual([TOLD]));
    expect(location.pathname).toBe(`/reservations/${ID}`);
  });

  it('stays when the time runs out while the press is on its way, and tells the list nothing', async () => {
    server(confirmed({ status: 'Pending', confirmBy: new Date(Date.now() + 5000).toISOString() }));
    const { answer } = await pressed();
    await pause();
    await act(() => new Promise((done) => setTimeout(done, 4000)));

    await answer();

    await sees(() => expect(panel()).toContain('The time to confirm the reservation has run out.'));
    expect(panel()).not.toContain('Could not hold the new dates');
    expect(location.pathname).toBe(`/reservations/${ID}/dates`);
    expect(toldFailures()).toEqual([]);
  }, 20_000);
});
