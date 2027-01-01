// @vitest-environment jsdom
/**
 * What a tab keeps of a panel, and what "Try again" does after a reload (N2 to N4, N8, N9), with answers as the server
 * gives them. Opening the application again in one test is a reload: the tab keeps what it holds.
 */
import { act, cleanup, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, expect, vi } from 'vitest';

import { A, it, open, replyWith, ROOM_1, settle, wideWindow, type Reply } from '../test-support/application';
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

beforeEach(() => {
  localStorage.clear();
  wideWindow();
  writes = [];
  next = lost;
  everywhere = true;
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
    return path === '/availability/free-rooms'
      ? { body: { items: [{ roomId: ROOM_1, hotelId: A }], total: 1 } }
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
/** The button of the panel, which the page beside it may have too. */
const press = async (name: string, within_: HTMLElement = document.querySelector('[data-panel]')!) => {
  fireEvent.click(within(within_).getByRole('button', { name }), { detail: 1 });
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
