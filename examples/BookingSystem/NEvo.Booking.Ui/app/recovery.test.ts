// @vitest-environment jsdom
/**
 * What a tab keeps of a panel, and what "Try again" does after a reload (N2 to N4, N8, N9), with answers as the server
 * gives them. Opening the application again in one test is a reload: the tab keeps what it holds.
 */
import { act, cleanup, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, vi } from 'vitest';

import { KEPT_FOR } from '../shared/step/steps';
import {
  A,
  B,
  it,
  open,
  replyWith,
  resizableWindow,
  ROOM_1,
  ROOM_2,
  settle,
  toldFailures,
  wideWindow,
  type Reply,
} from '../test-support/application';
import { createBookingRouter } from './router';

vi.mock('../shared/session', () => ({
  currentToken: () => 'token',
  currentUserName: () => 'maria',
  signIn: vi.fn(),
  signOut: vi.fn(),
  signOutEverywhere: vi.fn(),
}));

const VERSION = '00000000000000000000000000000001';
const HOTEL_VERSION = '0000000000000000000000000000000a';
const HELD = '30000000-0000-0000-0000-000000000301';
const lost: Reply = { status: 0, body: {} };
const done = (version: string): Reply => ({ body: { version } });
const refused = (code: string): Reply => ({ status: 409, body: { nevoCode: code } });

let writes: { path: string; body: Record<string, unknown> }[];
/** What the next write is answered with. */
let next: Reply;
let permissions: string[];
/** Whether the rights are for all hotels, or for hotel A alone. */
let everywhere: boolean;

const day = (ahead: number) => new Date(Date.now() + ahead * 86_400_000).toISOString().slice(0, 10);
/** `null`: the server refuses to give it. */
let reservation: Record<string, unknown> | null;
/** What is there; a test takes away from it. */
let hotels: { hotelId: string; name: string | null; version: string }[];
let rooms: string[];
/** The hotels have no rooms, so one can be deleted. */
let noRooms: boolean;

beforeEach(() => {
  localStorage.clear();
  wideWindow();
  writes = [];
  next = lost;
  everywhere = true;
  hotels = [
    { hotelId: A, name: 'Hotel A', version: HOTEL_VERSION },
    { hotelId: B, name: 'Hotel B', version: HOTEL_VERSION },
  ];
  rooms = [ROOM_1];
  noRooms = false;
  permissions = [
    'rooms.read',
    'rooms.manage',
    'hotels.manage',
    'availability.read',
    'reservations.read',
    'reservations.manage',
  ];
  reservation = {
    reservationId: HELD,
    hotelId: A,
    roomId: ROOM_1,
    roomName: 'A 101',
    start: day(5),
    end: day(8),
    status: 'Confirmed',
    confirmBy: null,
    proposal: null,
    version: VERSION,
  };
  replyWith((url, { method, body }) => {
    const path = url.pathname.replace('/api', '');
    if (method !== 'GET') {
      writes.push({ path, body: body as Record<string, unknown> });

      return next;
    }
    if (path.endsWith('/my-rights')) {
      const module = path.split('/')[1]!;

      return {
        body: {
          rights: permissions
            .filter((permission) =>
              module === 'room-management' ? /^(rooms|hotels)\./.test(permission) : permission.startsWith(`${module}.`),
            )
            .map((permission) => ({ permission, allHotels: everywhere, hotels: everywhere ? [] : [A] })),
        },
      };
    }
    if (path === `/reservations/${HELD}`) {
      return reservation ? { body: reservation } : { status: 403, body: {} };
    }
    if (noRooms && path.endsWith('/rooms')) {
      return { body: { items: [], total: 0 } };
    }
    if (path === '/room-management/hotels') {
      return { body: { items: hotels, total: hotels.length } };
    }
    return path === '/availability/free-rooms'
      ? { body: { items: rooms.map((roomId) => ({ roomId, hotelId: A })), total: rooms.length } }
      : undefined;
  });
});
afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const application = (address: string) => open(address, createBookingRouter);
/** The page is loaded again at the address it had. */
const reload = async () => {
  const address = location.pathname + location.search;
  cleanup();

  return application(address);
};
/** Each click is in another place: a second one in the same place right after is held back as a double click. */
let clientX = 0;
/** The button of the panel, which the page beside it may have too. */
const press = async (name: string, within_: HTMLElement = document.querySelector('[data-panel]')!) => {
  fireEvent.click(within(within_).getByRole('button', { name }), { detail: 1, clientX: (clientX += 100) });
  await settle();
};
const field = (name: string) => screen.getByRole<HTMLInputElement>('textbox', { name });
const type = (label: string, value: string) => fireEvent.change(field(label), { target: { value } });
const panel = () => document.querySelector('[data-panel]')!.textContent!.replace(/\s/g, ' ');
const kept = () => Object.values({ ...sessionStorage }).join('');
const unknown = (action: string) => `We do not know whether “${action}” was done`;

const FORMS = [
  {
    address: `/rooms/${ROOM_1}`,
    label: 'Room name',
    button: 'Save changes',
    message: 'Changes saved: Oak',
    version: VERSION,
    contents: { hotelId: A, roomId: ROOM_1, name: 'Oak', capacity: 2, version: VERSION },
  },
  {
    address: '/rooms/new',
    label: 'Room name',
    button: 'Add room',
    message: 'Room added: Oak. It can be reserved in a moment.',
    version: VERSION,
    contents: { hotelId: A, name: 'Oak', capacity: 2 },
  },
  {
    address: `/hotels/${A}`,
    label: 'Name of the hotel',
    button: 'Save name',
    message: 'Name saved: Oak',
    version: HOTEL_VERSION,
    contents: { hotelId: A, name: 'Oak', version: HOTEL_VERSION },
  },
  {
    address: '/hotels/new',
    label: 'Name of the hotel',
    button: 'Add hotel',
    message: 'Hotel added: Oak',
    version: HOTEL_VERSION,
    contents: { name: 'Oak' },
  },
];

/** A press whose answer is lost, and then a reload. */
const lostAndReloaded = async ({ address, label, button }: (typeof FORMS)[number]) => {
  await application(address);
  type(label, 'Oak');
  await press(button);
  await reload();
};

it.each(FORMS)('$button: sends nothing after a reload, and "Try again" sends the same once more', async (form) => {
  await lostAndReloaded(form);

  expect(screen.getByText(unknown(form.button))).toBeTruthy();
  expect(field(form.label).value).toBe('Oak');
  expect(writes).toHaveLength(1);
  expect(writes[0]!.body).toMatchObject(form.contents);

  next = done(form.version);
  await press('Try again');

  expect(writes).toHaveLength(2);
  expect(writes[1]).toEqual(writes[0]);
  expect(screen.getByText(form.message)).toBeTruthy();
  expect(screen.queryByText(unknown(form.button))).toBeNull();

  await reload();
  expect(screen.queryByText(unknown(form.button))).toBeNull();
});

it('says that it was done and changed since, from the version of the answer and the one it reads (N4)', async () => {
  await lostAndReloaded(FORMS[0]!);
  // The room is read with another version than the repeated change made.
  next = done('00000000000000000000000000000002');

  await press('Try again');

  expect(screen.getByText('This was done. It has been changed since.')).toBeTruthy();
  expect(screen.queryByText('Changes saved: Oak')).toBeNull();
});

it('says so when "Try again" gets no answer either, and keeps the operation over another reload', async () => {
  await lostAndReloaded(FORMS[0]!);

  await press('Try again');

  expect(screen.getByText('There is still no answer. Try again: it is not done twice.')).toBeTruthy();
  await reload();
  expect(screen.getByText(unknown('Save changes'))).toBeTruthy();
  expect(writes[1]).toEqual(writes[0]);
});

it('forgets the operation on "Close", and keeps what was typed', async () => {
  await lostAndReloaded(FORMS[0]!);

  await press('Close', screen.getByRole('alert'));
  await reload();

  expect(screen.queryByText(unknown('Save changes'))).toBeNull();
  expect(field('Room name').value).toBe('Oak');
});

it('says that it can no longer be found out when the server says it is too old', async () => {
  await lostAndReloaded(FORMS[0]!);
  next = refused('operation.expired');

  await press('Try again');

  expect(screen.getByText('It can no longer be found out whether “Save changes” was done')).toBeTruthy();
  expect(screen.queryByRole('button', { name: 'Try again' })).toBeNull();
});

it('makes another operation when the contents are others (N2)', async () => {
  await lostAndReloaded(FORMS[0]!);
  type('Room name', 'Pine');

  await press('Save changes');

  expect(writes[1]!.body).toMatchObject({ name: 'Pine' });
  expect(writes[1]!.body.operationId).not.toBe(writes[0]!.body.operationId);
});

it('drops what a form kept when its panel is left (N9)', async () => {
  await application(`/rooms/${ROOM_1}`);
  type('Room name', 'Oak');
  await press('Save changes');

  await press('Close', document.body);
  await application(`/rooms/${ROOM_1}`);

  expect(kept()).toBe('');
});

it('keeps in the tab what the user typed, and nothing that was read or that signs in (N9)', async () => {
  await application(`/rooms/${ROOM_1}`);
  type('Room name', 'Oak');

  expect(JSON.parse(Object.values({ ...sessionStorage })[0]!)[`room:${ROOM_1}/room`].draft).toEqual({
    name: 'Oak',
    version: VERSION,
    hotelId: A,
  });
  expect(kept()).not.toContain('A 101');
  expect(kept()).not.toContain('token');
});

it.each([
  ['a room', `/rooms/${ROOM_1}`, 'Room name', 'A 101'],
  ['a hotel', `/hotels/${A}`, 'Name of the hotel', 'Hotel A'],
])('shows of %s only what was typed once it may not be read, and keeps the step (N8)', async (_, address, label, read) => {
  await application(address);
  type(label, 'Oak');
  // No right in any hotel: the place itself is not the user's any more.
  everywhere = false;
  permissions = ['availability.read', 'reservations.read'];

  await reload();

  expect(location.pathname).toBe(address);
  // Nothing of it in the list behind the panel either.
  expect(document.body.textContent).not.toContain(read);
  const shown = document.querySelector('[data-panel]')!;
  expect(shown.querySelector('[role=alert]')!.textContent).toContain('You no longer have access to this');
  expect([...shown.querySelectorAll('dd')].map((one) => one.textContent)).toEqual(['Oak']);
  expect(shown.textContent).not.toContain(read);
  expect(shown.querySelector('input, button')).toBeNull();
});

/** A calendar that loses the focus forgets the arrival, and the step is focused in an animation frame. */
const chooseDays = async () => {
  await act(() => new Promise((done) => requestAnimationFrame(done)));
  const cells = [...document.querySelectorAll<HTMLElement>('[data-panel] [role=gridcell] [role=button]')].filter(
    (cell) => cell.getAttribute('aria-disabled') !== 'true',
  );
  const [arrival, departure] = cells.slice(-2);
  await act(async () => void fireEvent.click(arrival!));
  await act(async () => void fireEvent.click(departure!));
  await settle();
};
const holdLostAndReloaded = async () => {
  await application(`/reservations/${HELD}/dates`);
  await settle();
  await chooseDays();
  await press('Hold new dates');

  return reload();
};

it('repeats a hold after a reload with the days that were sent, and returns to the reservation', async () => {
  const { router } = await holdLostAndReloaded();
  await settle();
  expect(screen.getByText(unknown('Hold new dates'))).toBeTruthy();
  expect(panel()).toContain('1 night');
  expect(writes).toHaveLength(1);
  expect(writes[0]!.body).toMatchObject({ hotelId: A, reservationId: HELD, version: VERSION });

  next = done(VERSION);
  await press('Try again');
  await settle();

  expect(writes[1]).toEqual(writes[0]);
  expect(router.state.location.pathname).toBe(`/reservations/${HELD}`);
});

it('confirms after a reload with the identity and the version of the first press', async () => {
  reservation = { ...reservation!, status: 'Pending', confirmBy: new Date(Date.now() + 600_000).toISOString() };
  await application(`/reservations/${HELD}`);
  await press('Confirm reservation');
  await reload();
  expect(screen.getByText(unknown('Confirm reservation'))).toBeTruthy();

  next = done(VERSION);
  await press('Try again');

  expect(writes[1]).toEqual(writes[0]);
  expect(writes[0]!.body).toMatchObject({ hotelId: A, reservationId: HELD, version: VERSION });
  expect(screen.queryByText(unknown('Confirm reservation'))).toBeNull();
});

it('says nothing about an earlier operation in a panel that kept none', async () => {
  await application(`/rooms/${ROOM_1}`);

  expect(screen.queryByRole('alert')).toBeNull();
  expect(field('Room name').value).toBe('A 101');
});

it('shows of a change of dates only the chosen days once the reservation may not be read (N8)', async () => {
  await application(`/reservations/${HELD}/dates`);
  await settle();
  await chooseDays();
  // The right is gone, and the server answers so.
  permissions = ['rooms.read', 'rooms.manage', 'availability.read'];
  everywhere = false;
  reservation = null;

  await reload();
  await settle();

  expect(location.pathname).toBe(`/reservations/${HELD}/dates`);
  const shown = document.querySelector('[data-panel]')!;
  expect(shown.querySelector('[role=alert]')!.textContent).toContain('You no longer have access to this');
  expect([...shown.querySelectorAll('dd')].map((one) => one.textContent)).toEqual([expect.stringContaining('1 night')]);
  expect(document.body.textContent).not.toContain('A 101');
});

const OTHER = '00000000000000000000000000000002';
const changedSince = 'This was done. It has been changed since.';
const stillUnknown = 'There is still no answer. Try again: it is not done twice.';
const proposal = () => ({ start: day(9), end: day(11), confirmBy: new Date(Date.now() + 600_000).toISOString() });
const pending = () => ({ status: 'Pending', confirmBy: new Date(Date.now() + 600_000).toISOString() });
/** The reservation as somebody else left it, with another version. */
const changed = (more: Record<string, unknown>) => (reservation = { ...reservation!, ...more, version: OTHER });
const atReservation = async (more: Record<string, unknown>) => {
  reservation = { ...reservation!, ...more };
  const app = await application(`/reservations/${HELD}`);
  await settle();

  return app;
};
const operation = (write: number) => writes[write]!.body.operationId;

it.each([
  ['Confirm reservation', 'Confirm new dates', pending, () => ({ status: 'Confirmed', proposal: proposal() })],
  ['Confirm new dates', 'Confirm reservation', () => ({ proposal: proposal() }), () => ({ proposal: null, ...pending() })],
])('names a lost "%s" by what was sent, not by what the reservation waits for now', async (sent, other, before, after) => {
  await atReservation(before());
  await press(sent);
  changed(after());

  await reload();
  await settle();

  expect(screen.getByText(unknown(sent))).toBeTruthy();
  expect(screen.queryByText(unknown(other))).toBeNull();
});

it('never repeats the confirmation of a reservation by "Confirm new dates" (N3)', async () => {
  await atReservation(pending());
  await press('Confirm reservation');
  changed({ status: 'Confirmed', proposal: proposal() });
  await reload();
  await settle();

  await press('Confirm new dates');

  expect(operation(1)).not.toBe(operation(0));
  expect(writes[1]!.body.version).toBe(OTHER);
});

it.each([
  ['Confirm reservation', pending, 'The room is reserved'],
  ['Keep present dates', () => ({ proposal: proposal() }), 'The present dates stay'],
])('says that it was changed since when "%s" itself repeats and it is done (N4)', async (button, before, notice) => {
  await atReservation(before());
  await press(button);
  await reload();
  await settle();
  next = done(OTHER);

  await press(button);
  await settle();

  expect(writes[1]).toEqual(writes[0]);
  expect(screen.getByText(changedSince)).toBeTruthy();
  expect(screen.queryByText(notice)).toBeNull();
});

it('keeps the message about an unfinished operation over another layout and the step "Change dates" (N3)', async () => {
  const layout = resizableWindow();
  await atReservation(pending());
  // The panel's own failure survives a layout rebuild via the step store; after a reload RecoveryNotice takes over.
  await press('Confirm reservation');
  await layout.becomePhone();
  expect(screen.getByText('Could not confirm the reservation')).toBeTruthy();

  const { router } = await reload();
  await settle();
  expect(screen.getByText(unknown('Confirm reservation'))).toBeTruthy();
  await press('Try again');
  expect(screen.getByText(stillUnknown)).toBeTruthy();

  await act(() => router.navigate({ to: '/reservations/$reservationId/dates', params: { reservationId: HELD } }));
  await settle();
  await act(async () => router.history.back());
  await settle();

  expect(screen.getByText(stillUnknown)).toBeTruthy();
});

it('keeps it over another layout while "Try again" runs, and tells the answer', async () => {
  const layout = resizableWindow();
  await atReservation(pending());
  await press('Confirm reservation');
  await reload();
  await settle();
  let answer!: () => void;
  next = new Promise((resolve) => (answer = () => resolve({ body: { version: VERSION } })));
  await press('Try again');

  await layout.becomePhone();
  expect(screen.getByText(unknown('Confirm reservation'))).toBeTruthy();

  await act(async () => answer());
  await settle();

  expect(screen.queryByText(unknown('Confirm reservation'))).toBeNull();
  expect(screen.getByText('The room is reserved')).toBeTruthy();
});

it('makes no identity on "Try again": after 24 hours it sends nothing and says so', async () => {
  await application(`/rooms/${ROOM_1}`);
  type('Room name', 'Oak');
  await press('Save changes');
  await reload();
  const later = Date.now() + KEPT_FOR;
  vi.spyOn(Date, 'now').mockReturnValue(later);

  await press('Try again');

  expect(writes).toHaveLength(1);
  expect(screen.getByText('It can no longer be found out whether “Save changes” was done')).toBeTruthy();
  await press('Save changes');
  expect(operation(1)).not.toBe(operation(0));
});

it.each([
  ['takes a hotel from the list and closes its panel', true, '/hotels'],
  ['takes the name from a hotel of a manager, which stays', false, `/hotels/${A}`],
])('%s also when "Try again" deletes it', async (_, forAll, address) => {
  everywhere = forAll;
  noRooms = true;
  await application(`/hotels/${A}`);
  await press('Delete hotel');
  await press('Delete hotel');
  await reload();
  await settle();
  // Done: it is not in the list, or it is there without its name.
  hotels = forAll ? [hotels[1]!] : [{ ...hotels[0]!, name: null }, hotels[1]!];
  next = done(HOTEL_VERSION);

  await press('Try again');
  await settle();

  expect(location.pathname).toBe(address);
  expect(screen.queryByRole('button', { name: 'Hotel A' })).toBeNull();
  expect(screen.getByText(forAll ? 'Hotel deleted: Hotel A' : 'Name of the hotel removed: Hotel A')).toBeTruthy();
  if (!forAll) {
    expect(field('Name of the hotel').value).toBe('');
  }
});


it('adds another room in a step that was left while the first one is still unanswered', async () => {
  next = 'never';
  const { router } = await application('/rooms/new');
  await settle();
  type('Room name', 'Oak');
  await press('Add room');
  await press('Close', document.body);
  await act(() => router.navigate({ to: '/rooms/new' }));
  await settle();

  type('Room name', 'Pine');
  await press('Add room');

  expect(writes.map((write) => write.body.name)).toEqual(['Oak', 'Pine']);
});

it('reserves another room in a summary that was left while the first one is still unanswered', async () => {
  rooms = [ROOM_1, ROOM_2];
  next = 'never';
  const summary = (roomId: string) =>
    `/reservations/new/summary?arrival=${day(5)}&departure=${day(8)}&people=2&stayRoom=${roomId}`;
  const { router } = await application(summary(ROOM_1));
  await settle();
  await press('Reserve room');
  await act(async () => router.history.push('/reservations'));
  await settle();
  await act(async () => router.history.push(summary(ROOM_2)));
  await settle();

  await press('Reserve room');

  expect(writes.map((write) => write.body.roomId)).toEqual([ROOM_1, ROOM_2]);
});

it.each([
  ['a room', '/rooms/new', 'Room name', 'rooms.manage'],
  ['a hotel', '/hotels/new', 'Name of the hotel', 'hotels.manage'],
])('shows of %s being added only what was typed once the right to add it is gone', async (_, address, label, right) => {
  await application(address);
  await settle();
  type(label, 'Oak');
  permissions = permissions.filter((permission) => permission !== right);

  await reload();
  await settle();

  expect([...document.querySelectorAll('[data-panel] dd')].map((one) => one.textContent)).toContain('Oak');
  expect(document.querySelector('[data-panel] input')).toBeNull();
});

it('names the unfinished operation of a room that is not there any more (N3)', async () => {
  await application(`/rooms/${ROOM_1}`);
  type('Room name', 'Oak');
  await press('Save changes');
  replyWith((url, { method }) =>
    method === 'GET' && url.pathname.endsWith('/rooms') ? { body: { items: [], total: 0 } } : undefined,
  );

  await reload();
  await settle();

  expect(screen.getByText(unknown('Save changes'))).toBeTruthy();
  expect([...document.querySelectorAll('[data-panel] dd')].map((one) => one.textContent)).toContain('Oak');
});

it('names a lost "Hold new dates" of a reservation that is not there (N3)', async () => {
  await holdLostAndReloaded();
  replyWith((url, { method }) =>
    method === 'GET' && url.pathname.endsWith(HELD) ? { status: 404, body: {} } : undefined,
  );

  await reload();
  await settle();

  expect(screen.getByText(unknown('Hold new dates'))).toBeTruthy();
});

it('shows what was typed also when the last right is gone (N8)', async () => {
  await application(`/rooms/${ROOM_1}`);
  type('Room name', 'Oak');
  permissions = [];

  await reload();
  await settle();

  expect([...document.querySelectorAll('[data-panel] dd')].map((one) => one.textContent)).toEqual(['Oak']);
  expect(document.body.textContent).not.toContain('A 101');
});

it.each(FORMS.filter((form) => form.address !== '/rooms/new' && form.address !== '/hotels/new'))(
  'says that it was changed since when "$button" itself repeats and it is done (N4)',
  async (form) => {
    await lostAndReloaded(form);
    await settle();
    next = done(OTHER);

    await press(form.button);
    await settle();

    expect(writes[1]).toEqual(writes[0]);
    expect(screen.getByText(changedSince)).toBeTruthy();
    expect(screen.queryByText(form.message)).toBeNull();
  },
);

it('takes a hotel from the list when "Try again" finds it deleted already', async () => {
  noRooms = true;
  await application(`/hotels/${A}`);
  await press('Delete hotel');
  await press('Delete hotel');
  await reload();
  await settle();
  hotels = [hotels[1]!];
  next = { status: 404, body: {} };

  await press('Try again');
  await settle();

  expect(location.pathname).toBe('/hotels');
  expect(screen.getByText('Hotel deleted: Hotel A')).toBeTruthy();
});

it('says that it was changed since when "Take out of use" itself repeats and it is done (N4)', async () => {
  await application(`/rooms/${ROOM_1}`);
  await press('Take out of use');
  await press('Take room out of use');
  await reload();
  await settle();
  next = done(OTHER);

  await press('Take out of use');
  await press('Take room out of use');
  await settle();

  expect(writes[1]).toEqual(writes[0]);
  expect(screen.getByText(changedSince)).toBeTruthy();
  expect(location.pathname).toBe(`/rooms/${ROOM_1}`);
});

it.each(['Try again', 'Delete hotel'])(
  'says of a hotel that stays that it was changed since, when "%s" finds it named again (N4)',
  async (button) => {
    everywhere = false;
    noRooms = true;
    await application(`/hotels/${A}`);
    await press('Delete hotel');
    await press('Delete hotel');
    await reload();
    await settle();
    // The answer names the version the deletion made; the list has another one.
    next = done(OTHER);

    await press(button);
    if (button === 'Delete hotel') {
      await press(button);
    }
    await settle();

    expect(writes[1]).toEqual(writes[0]);
    expect(screen.getByText(changedSince)).toBeTruthy();
    expect(screen.queryByText('Name of the hotel removed: Hotel A')).toBeNull();
  },
);

const summaryAddress = () => `/reservations/new/summary?arrival=${day(5)}&departure=${day(8)}&people=2&stayRoom=${ROOM_1}`;
const nothing = () => {};

/** Every operation that "Try again" can repeat, by the button that starts it. */
const OPERATIONS = [
  { button: 'Confirm reservation', before: () => (reservation = { ...reservation!, ...pending() }) },
  { button: 'Confirm new dates', before: () => (reservation = { ...reservation!, proposal: proposal() }) },
  { button: 'Keep present dates', before: () => (reservation = { ...reservation!, proposal: proposal() }) },
  {
    button: 'Cancel reservation',
    start: async () => {
      await press('Cancel reservation');
      await press('Cancel reservation');
    },
  },
  {
    button: 'Reserve again',
    before: () =>
      (reservation = { ...reservation!, status: 'Pending', confirmBy: new Date(Date.now() - 60_000).toISOString() }),
  },
  {
    button: 'Hold new dates',
    address: () => `/reservations/${HELD}/dates`,
    start: async () => {
      await chooseDays();
      await press('Hold new dates');
    },
  },
  { button: 'Reserve room', address: summaryAddress },
  {
    button: 'Save changes',
    address: () => `/rooms/${ROOM_1}`,
    start: async () => {
      type('Room name', 'Oak');
      await press('Save changes');
    },
  },
  {
    button: 'Take out of use',
    address: () => `/rooms/${ROOM_1}`,
    start: async () => {
      await press('Take out of use');
      await press('Take room out of use');
    },
  },
  {
    button: 'Add room',
    address: () => '/rooms/new',
    start: async () => {
      type('Room name', 'Oak');
      await press('Add room');
    },
  },
  {
    button: 'Save name',
    address: () => `/hotels/${A}`,
    start: async () => {
      type('Name of the hotel', 'Oak');
      await press('Save name');
    },
  },
  {
    button: 'Save name',
    address: () => `/hotels/${A}`,
    before: () => (hotels = [{ ...hotels[0]!, name: null }, hotels[1]!]),
    start: async () => {
      type('Name of the hotel', 'Oak');
      await press('Save name');
    },
  },
  {
    button: 'Add hotel',
    address: () => '/hotels/new',
    start: async () => {
      type('Name of the hotel', 'Oak');
      await press('Add hotel');
    },
  },
  {
    button: 'Delete hotel',
    address: () => `/hotels/${A}`,
    before: () => (noRooms = true),
    start: async () => {
      await press('Delete hotel');
      await press('Delete hotel');
    },
  },
].map((one) => ({
  button: one.button,
  address: one.address ?? (() => `/reservations/${HELD}`),
  start: one.start ?? (() => press(one.button)),
  before: one.before ?? nothing,
}));

/** An answer that comes when the test says so. */
const held = () => {
  let answer!: (reply: { status: number; body: unknown }) => void;
  next = new Promise((resolve) => (answer = resolve));

  return async (status: number, body: unknown = {}) => {
    await act(async () => answer({ status, body }));
    await settle();
  };
};
const leaveThePanel = async () => {
  await press('Close', document.body);
  await settle();
};
const visit = async (operation: (typeof OPERATIONS)[number]) => {
  operation.before();
  await application(operation.address());
  await settle();
};
/** The failure above the list after the button itself, when its panel was left before the answer. */
const failureOfTheButton = async (operation: (typeof OPERATIONS)[number], status: number, body?: unknown) => {
  await visit(operation);
  const answer = held();
  await operation.start();
  await leaveThePanel();
  await answer(status, body);
  await vi.waitFor(() => expect(toldFailures()).toHaveLength(1));
  const told = toldFailures();
  cleanup();
  sessionStorage.clear();

  return told;
};
/** Leaves an operation without an answer, reloads, presses "Try again" and leaves the panel before its answer. */
const triedAgainAndLeft = async (operation: (typeof OPERATIONS)[number], status: number, body?: unknown) => {
  await visit(operation);
  next = lost;
  await operation.start();
  await reload();
  await settle();
  const answer = held();
  await press('Try again');
  await leaveThePanel();
  await answer(status, body);
};

it.each(OPERATIONS)(
  '$button: "Try again" with no answer after the panel was left says what the button says (K4)',
  async (operation) => {
    const told = await failureOfTheButton(operation, 0);

    await triedAgainAndLeft(operation, 0);

    await vi.waitFor(() => expect(toldFailures()).toEqual(told));
  },
);

it.each(
  ['Confirm reservation', 'Save changes', 'Save name'].flatMap((button) =>
    (
      [
        ['a conflict', 409, { nevoCode: 'operation.conflict' }],
        ['a lost right', 403, {}],
        ['too old', 409, { nevoCode: 'operation.expired' }],
      ] as const
    ).map(([name, status, body]) => ({ button, name, status, body })),
  ),
)('$button: says the failure of "Try again" above the list also for $name', async ({ button, status, body }) => {
  const operation = OPERATIONS.find((one) => one.button === button)!;
  const told = await failureOfTheButton(operation, status, body);
  reservation = { ...reservation!, status: 'Confirmed', confirmBy: null };

  await triedAgainAndLeft(operation, status, body);

  await vi.waitFor(() => expect(toldFailures()).toEqual(told));
});

it('says above the list that a room out of use was not taken, where its panel has nothing to say it with', async () => {
  await application(`/rooms/${ROOM_1}`);
  await settle();
  await press('Take out of use');
  await press('Take room out of use');
  replyWith((url, { method }) => {
    if (method !== 'GET') {
      return { status: 409, body: { nevoCode: 'room.inactive' } };
    }
    return url.pathname.endsWith('/rooms')
      ? {
          body: {
            items: [{ roomId: ROOM_1, hotelId: A, name: 'A 101', capacity: 2, status: 'Inactive', version: OTHER }],
            total: 1,
          },
        }
      : undefined;
  });
  await reload();
  await settle();

  await press('Try again');

  await vi.waitFor(() => expect(toldFailures()).toEqual([expect.stringContaining('Could not take the room out of use')]));
});

it('says above the list that the name of a hotel that is gone was not saved', async () => {
  await application(`/hotels/${A}`);
  type('Name of the hotel', 'Oak');
  await press('Save name');
  hotels = [hotels[1]!];
  await reload();
  await settle();
  next = { status: 404, body: {} };

  await press('Try again');

  await vi.waitFor(() => expect(toldFailures()).toEqual([expect.stringContaining('Could not save the name')]));
});

describe('a draft for a hotel that another tab has left (N3, N9)', () => {
  it.each([
    ['Add room', '/rooms/new'],
    ['Save changes', `/rooms/${ROOM_1}`],
  ])('changes to its hotel and keeps what "%s" sent', async (button, address) => {
    await application(address);
    await settle();
    type('Room name', 'Oak');
    await press(button);
    localStorage.setItem('nevo-booking.hotel', B);

    await reload();
    await settle();

    expect(screen.getByText(unknown(button))).toBeTruthy();
    expect(field('Room name').value).toBe('Oak');
    expect(localStorage.getItem('nevo-booking.hotel')).toBe(A);
    expect(screen.queryByText('You no longer have access to this')).toBeNull();
  });
});
