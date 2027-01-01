// @vitest-environment jsdom
/** The actions on a room, on the pages of the application, with a network that answers as the services do. */
import { act, cleanup, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, vi } from 'vitest';

import { createBookingRouter } from '../../../app/router';
import { signIn } from '../../../shared/session';
import { A, it, open, replyWith, resizableWindow, settle, toldFailures, wideWindow, type Reply } from '../../../test-support/application';
import type { Room } from '../read-model';

vi.mock('../../../shared/session', () => ({
  currentToken: () => 'token',
  currentUserName: () => 'maria',
  signIn: vi.fn(),
  signOut: vi.fn(),
  signOutEverywhere: vi.fn(),
}));

const R1 = '30000000-0000-0000-0000-000000000001';
const R2 = '30000000-0000-0000-0000-000000000002';
const R3 = '30000000-0000-0000-0000-000000000003';

interface StayRow {
  reservationId: string;
  hotelId: string;
  roomId: string;
  roomName: string;
  start: string;
  end: string;
  status: 'Confirmed' | 'Pending';
  confirmBy: string | null;
  proposal: null;
}

let roomsList: Room[];
let staysByRoom: Record<string, StayRow[]>;
let canReadReservations: boolean;
let roomsReadFails: number | false;
let staysReadFails: boolean;
let staysGate: (() => Promise<void>) | undefined;
/** The room list is answered once this resolves. */
let roomsGate: Promise<void> | undefined;
let writes: { path: string; body: Record<string, unknown> }[];
let answers: (Reply | ((body: Record<string, unknown>) => Reply))[];

const refusal = (status: number, nevoCode?: string): Reply => ({
  status,
  body: { nevoOutcome: 'failed', nevoCode },
});

const stayRow = (id: string, roomId: string, status: 'Confirmed' | 'Pending'): StayRow => ({
  reservationId: id,
  hotelId: A,
  roomId,
  roomName: 'A 101',
  start: '2026-12-28',
  end: '2026-12-30',
  status,
  confirmBy: status === 'Pending' ? '2026-12-28T12:00:00Z' : null,
  proposal: null,
});

function server() {
  replyWith((url, { method, body }) => {
    const path = url.pathname.replace('/api', '');
    if (path.endsWith('/my-rights')) {
      const service = path.split('/')[1] as 'room-management' | 'availability' | 'reservations';
      const permissions = {
        'room-management': ['hotels.manage', 'rooms.manage', 'rooms.read'],
        availability: ['availability.read'],
        reservations: canReadReservations ? ['reservations.read', 'reservations.manage'] : [],
      }[service];

      return {
        body: {
          rights: permissions.map((permission) => ({ permission, allHotels: false, hotels: [A] })),
        },
      };
    }
    if (path === '/room-management/hotels') {
      return { body: { items: [{ hotelId: A, name: 'Hotel A', version: 'v-hotel-a' }], total: 1 } };
    }
    if (method === 'POST') {
      const sent = body as Record<string, unknown>;
      writes.push({ path, body: sent });
      const answer = answers.shift();
      if (answer) {
        return typeof answer === 'function' ? answer(sent) : answer;
      }
      if (path === '/room-management/rooms') {
        roomsList = [
          ...roomsList,
          {
            roomId: sent.roomId as string,
            hotelId: sent.hotelId as string,
            name: sent.name as string,
            capacity: sent.capacity as number,
            status: 'Active',
            version: 'v-new',
          },
        ];
      } else if (path === '/room-management/rooms/change') {
        roomsList = roomsList.map((room) =>
          room.roomId === sent.roomId
            ? { ...room, name: sent.name as string, capacity: sent.capacity as number, version: 'v-changed' }
            : room,
        );
      } else if (path === '/room-management/rooms/deactivate') {
        roomsList = roomsList.map((room) =>
          room.roomId === sent.roomId ? { ...room, status: 'Inactive', version: 'v-inactive' } : room,
        );
      }
      return { body: {} };
    }
    if (path === '/room-management/rooms') {
      const respond = () =>
        roomsReadFails ? refusal(roomsReadFails) : { body: { items: roomsList, total: roomsList.length } };
      return roomsGate ? roomsGate.then(respond as () => { status?: number; body: unknown }) : respond();
    }
    if (path === '/reservations/find') {
      const respond = () => {
        if (staysReadFails) {
          return { status: 500, body: { nevoOutcome: 'failed' } };
        }
        const roomId = url.searchParams.get('roomId');
        const skip = Number(url.searchParams.get('skip') ?? 0);
        const take = Number(url.searchParams.get('take') ?? 20);
        const all = roomId ? (staysByRoom[roomId] ?? []) : [];
        return { body: { items: all.slice(skip, skip + take), total: all.length } };
      };
      if (staysGate) {
        return staysGate().then(respond);
      }
      return respond();
    }
    return undefined;
  });
}

beforeEach(() => {
  localStorage.clear();
  wideWindow();
  roomsList = [
    { roomId: R1, hotelId: A, name: 'A 101', capacity: 2, status: 'Active', version: 'v-r1' },
    { roomId: R2, hotelId: A, name: 'A 1000', capacity: 4, status: 'Active', version: 'v-r2' },
    { roomId: R3, hotelId: A, name: 'A 001', capacity: 2, status: 'Inactive', version: 'v-r3' },
  ];
  staysByRoom = {
    [R1]: [stayRow('s1', R1, 'Confirmed'), stayRow('s2', R1, 'Pending')],
    [R2]: [],
  };
  canReadReservations = true;
  roomsReadFails = false;
  staysReadFails = false;
  staysGate = undefined;
  roomsGate = undefined;
  writes = [];
  answers = [];
  server();
});

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

const panel = () => document.querySelector<HTMLElement>('[data-panel]')!;

describe('adding a room', () => {
  it('registers a room, notifies, and opens its panel', async () => {
    const { router } = await open('/rooms/new', createBookingRouter);

    fireEvent.change(within(panel()).getByLabelText('Room name'), { target: { value: '  A 202  ' } });
    fireEvent.click(within(panel()).getByRole('button', { name: 'Add room' }));
    await settle();

    expect(writes).toHaveLength(1);
    expect(writes[0]!.path).toBe('/room-management/rooms');
    expect(writes[0]!.body).toMatchObject({ hotelId: A, name: 'A 202', capacity: 2 });
    const newId = writes[0]!.body.roomId as string;
    expect(router.latestLocation.pathname).toBe(`/rooms/${newId}`);
    expect(screen.getByText('Room added: A 202. It can be reserved in a moment.')).toBeTruthy();
  });

  it('submits on Enter in the name field', async () => {
    const { router } = await open('/rooms/new', createBookingRouter);

    const nameInput = within(panel()).getByLabelText('Room name');
    fireEvent.change(nameInput, { target: { value: 'A 203' } });
    fireEvent.submit(nameInput.closest('form')!);
    await settle();

    expect(writes).toHaveLength(1);
    expect(writes[0]!.body).toMatchObject({ name: 'A 203', capacity: 2 });
    expect(router.latestLocation.pathname).toBe(`/rooms/${writes[0]!.body.roomId as string}`);
  });

  it('shows a duplicate hint for an existing active name and still allows adding', async () => {
    await open('/rooms/new', createBookingRouter);

    fireEvent.change(within(panel()).getByLabelText('Room name'), { target: { value: 'a 101' } });
    expect(within(panel()).getByText('A room in use already has this name. They are easy to mix up.')).toBeTruthy();

    fireEvent.click(within(panel()).getByRole('button', { name: 'Add room' }));
    await settle();
    expect(writes).toHaveLength(1);
    expect(writes[0]!.body).toMatchObject({ name: 'a 101', capacity: 2 });
  });

  it('keeps the typed draft when the server refuses name or capacity', async () => {
    answers = [refusal(409, 'room.name-too-long'), refusal(409, 'room.invalid-capacity')];
    await open('/rooms/new', createBookingRouter);

    const nameInput = within(panel()).getByLabelText<HTMLInputElement>('Room name');
    fireEvent.change(nameInput, { target: { value: 'A 303' } });
    fireEvent.click(within(panel()).getByRole('button', { name: 'Add room' }));
    await settle();

    expect(within(panel()).getByText('The name can have at most 100 characters.')).toBeTruthy();
    expect(nameInput.value).toBe('A 303');

    fireEvent.click(within(panel()).getByRole('button', { name: 'Add room' }));
    await settle();
    expect(within(panel()).getByText('The room must be for at least one person.')).toBeTruthy();
    expect(nameInput.value).toBe('A 303');
  });

  it('retries with the same roomId after a lost answer and treats matching room.already-registered as success', async () => {
    answers = [
      () => {
        throw new TypeError('Failed to fetch');
      },
      (sent) => {
        roomsList = [
          ...roomsList,
          {
            roomId: sent.roomId as string,
            hotelId: sent.hotelId as string,
            name: sent.name as string,
            capacity: sent.capacity as number,
            status: 'Active',
            version: 'v-404',
          },
        ];
        return refusal(409, 'room.already-registered');
      },
    ];
    const { router } = await open('/rooms/new', createBookingRouter);

    fireEvent.change(within(panel()).getByLabelText('Room name'), { target: { value: 'A 404' } });
    fireEvent.click(within(panel()).getByRole('button', { name: 'Add room' }));
    await settle();

    expect(within(panel()).getByText('Could not save the room')).toBeTruthy();

    fireEvent.click(within(panel()).getByRole('button', { name: 'Add room' }));
    await settle();

    expect(writes).toHaveLength(2);
    expect(writes[0]!.body.roomId).toBe(writes[1]!.body.roomId);
    expect(router.latestLocation.pathname).toBe(`/rooms/${writes[0]!.body.roomId as string}`);
    expect(screen.getByText('Room added: A 404. It can be reserved in a moment.')).toBeTruthy();
  });

  it('applies changed name or capacity via /rooms/change when room.already-registered has earlier values', async () => {
    let firstId = '';
    answers = [
      (sent) => {
        firstId = sent.roomId as string;
        // First request succeeded on the server with B 1 / 2, but the answer was lost.
        roomsList = [
          ...roomsList,
          { roomId: firstId, hotelId: A, name: 'B 1', capacity: 2, status: 'Active', version: 'v-b1' },
        ];
        throw new TypeError('Failed to fetch');
      },
      () => refusal(409, 'room.already-registered'),
    ];
    const { router } = await open('/rooms/new', createBookingRouter);

    const nameInput = within(panel()).getByLabelText<HTMLInputElement>('Room name');
    fireEvent.change(nameInput, { target: { value: 'B 1' } });
    fireEvent.click(within(panel()).getByRole('button', { name: 'Add room' }));
    await settle();

    // User edits both name and capacity before retrying.
    fireEvent.change(nameInput, { target: { value: 'B 2' } });
    fireEvent.click(within(panel()).getByRole('button', { name: 'More people' }));
    fireEvent.click(within(panel()).getByRole('button', { name: 'Add room' }));
    await settle();

    expect(writes).toHaveLength(3);
    expect(writes[1]!).toEqual({
      path: '/room-management/rooms',
      body: { operationId: expect.any(String), roomId: firstId, hotelId: A, name: 'B 2', capacity: 3 },
    });
    expect(writes[2]!).toEqual({
      path: '/room-management/rooms/change',
      body: { operationId: expect.any(String), version: 'v-b1', hotelId: A, roomId: firstId, name: 'B 2', capacity: 3 },
    });
    expect(router.latestLocation.pathname).toBe(`/rooms/${firstId}`);
    expect(screen.getByText('Room added: B 2. It can be reserved in a moment.')).toBeTruthy();
    expect(roomsList.find((r) => r.roomId === firstId)).toMatchObject({ name: 'B 2', capacity: 3 });
  });

  it('characterizes 401 on the follow-up /rooms/change after room.already-registered as a failed save without signIn', async () => {
    let firstId = '';
    answers = [
      (sent) => {
        firstId = sent.roomId as string;
        roomsList = [
          ...roomsList,
          { roomId: firstId, hotelId: A, name: 'B 1', capacity: 2, status: 'Active', version: 'v-b1' },
        ];
        throw new TypeError('Failed to fetch');
      },
      () => refusal(409, 'room.already-registered'),
      () => refusal(401),
    ];
    const { router } = await open('/rooms/new', createBookingRouter);

    const nameInput = within(panel()).getByLabelText<HTMLInputElement>('Room name');
    fireEvent.change(nameInput, { target: { value: 'B 1' } });
    fireEvent.click(within(panel()).getByRole('button', { name: 'Add room' }));
    await settle();

    fireEvent.change(nameInput, { target: { value: 'B 2' } });
    fireEvent.click(within(panel()).getByRole('button', { name: 'Add room' }));
    await settle();

    expect(writes).toHaveLength(3);
    expect(writes[1]!.path).toBe('/room-management/rooms');
    expect(writes[2]!.path).toBe('/room-management/rooms/change');
    expect(writes[2]!.body).toMatchObject({ version: 'v-b1', hotelId: A, roomId: firstId, name: 'B 2', capacity: 2 });
    expect(signIn).not.toHaveBeenCalled();
    expect(within(panel()).getByText('Could not save the room')).toBeTruthy();
    expect(router.latestLocation.pathname).toBe('/rooms/new');
  });

  it('says done but unread when the list read fails after adding, and Try again only reads', async () => {
    answers = [
      (sent) => {
        roomsList = [
          ...roomsList,
          {
            roomId: sent.roomId as string,
            hotelId: sent.hotelId as string,
            name: sent.name as string,
            capacity: sent.capacity as number,
            status: 'Active',
            version: 'v-505',
          },
        ];
        roomsReadFails = 500;
        return { body: {} };
      },
    ];
    const { router } = await open('/rooms/new', createBookingRouter);

    fireEvent.change(within(panel()).getByLabelText('Room name'), { target: { value: 'A 505' } });
    fireEvent.click(within(panel()).getByRole('button', { name: 'Add room' }));
    await settle();

    expect(within(panel()).getByText('Done, but the present state could not be read')).toBeTruthy();
    expect(writes).toHaveLength(1);

    roomsReadFails = false;
    fireEvent.click(within(panel()).getByRole('button', { name: 'Try again' }));
    await settle();

    expect(writes).toHaveLength(1);
    expect(router.latestLocation.pathname).toBe(`/rooms/${writes[0]!.body.roomId as string}`);
  });
});

describe('changing a room', () => {
  it('sends both name and capacity, updates the list, and notifies', async () => {
    await open(`/rooms/${R1}`, createBookingRouter);

    const save = within(panel()).getByRole<HTMLButtonElement>('button', { name: 'Save changes' });
    expect(save.disabled).toBe(true);

    fireEvent.change(within(panel()).getByLabelText('Room name'), { target: { value: 'A 101 bis' } });
    expect(save.disabled).toBe(false);

    fireEvent.click(save);
    await settle();

    expect(writes).toEqual([
      {
        path: '/room-management/rooms/change',
        body: { operationId: expect.any(String), version: 'v-r1', hotelId: A, roomId: R1, name: 'A 101 bis', capacity: 2 },
      },
    ]);
    expect(screen.getByText('Changes saved: A 101 bis')).toBeTruthy();
    expect(save.disabled).toBe(true);
  });

  it('locks both fields readOnly while a save is in flight', async () => {
    let release!: () => void;
    answers = [
      (sent) =>
        new Promise<{ body: unknown }>((resolve) => {
          release = () => {
            roomsList = roomsList.map((room) =>
              room.roomId === sent.roomId ? { ...room, name: sent.name as string, capacity: sent.capacity as number } : room,
            );
            resolve({ body: {} });
          };
        }),
    ];
    await open(`/rooms/${R1}`, createBookingRouter);

    const nameInput = within(panel()).getByLabelText<HTMLInputElement>('Room name');
    const capacityInput = within(panel()).getByLabelText<HTMLInputElement>('For how many people');
    fireEvent.change(nameInput, { target: { value: 'A 101 slow' } });
    fireEvent.click(within(panel()).getByRole('button', { name: 'Save changes' }));
    await settle();

    expect(nameInput.readOnly).toBe(true);
    expect(capacityInput.readOnly).toBe(true);

    await act(async () => {
      release();
    });
    await settle();

    expect(nameInput.readOnly).toBe(false);
    expect(nameInput.value).toBe('A 101 slow');
  });

  it('enables Save changes when typing a number and saves on the first click, and validates an emptied field', async () => {
    await open(`/rooms/${R1}`, createBookingRouter);

    const capacityInput = within(panel()).getByLabelText<HTMLInputElement>('For how many people');
    const save = within(panel()).getByRole<HTMLButtonElement>('button', { name: 'Save changes' });
    expect(save.disabled).toBe(true);

    // Clear the number input -> Save changes becomes enabled and first click shows error.
    fireEvent.input(capacityInput, { target: { value: '' } });
    expect(save.disabled).toBe(false);
    fireEvent.click(save);
    await settle();
    expect(within(panel()).getByText('The room must be for at least one person.')).toBeTruthy();
    expect(writes).toHaveLength(0);

    // Type a new number -> Save changes is enabled and first click saves it.
    fireEvent.input(capacityInput, { target: { value: '5' } });
    expect(save.disabled).toBe(false);
    fireEvent.click(save);
    await settle();
    expect(writes).toEqual([
      {
        path: '/room-management/rooms/change',
        body: { operationId: expect.any(String), version: 'v-r1', hotelId: A, roomId: R1, name: 'A 101', capacity: 5 },
      },
    ]);
  });

  it('submits changes on Enter in the name field', async () => {
    await open(`/rooms/${R1}`, createBookingRouter);

    const nameInput = within(panel()).getByLabelText('Room name');
    fireEvent.change(nameInput, { target: { value: 'A 101 enter' } });
    fireEvent.submit(nameInput.closest('form')!);
    await settle();

    expect(writes).toEqual([
      {
        path: '/room-management/rooms/change',
        body: { operationId: expect.any(String), version: 'v-r1', hotelId: A, roomId: R1, name: 'A 101 enter', capacity: 2 },
      },
    ]);
  });

  it('shows that the room was just taken out of use on room.inactive and refreshes the list', async () => {
    answers = [
      () => {
        roomsList = roomsList.map((room) => (room.roomId === R1 ? { ...room, status: 'Inactive' } : room));
        return refusal(409, 'room.inactive');
      },
    ];
    await open(`/rooms/${R1}`, createBookingRouter);

    fireEvent.change(within(panel()).getByLabelText('Room name'), { target: { value: 'A 101 new' } });
    fireEvent.click(within(panel()).getByRole('button', { name: 'Save changes' }));
    await settle();

    expect(within(panel()).getByText('This room was just taken out of use')).toBeTruthy();
  });

  it('keeps the typed draft on a lost answer, concurrency conflict, or 403', async () => {
    answers = [
      () => {
        throw new TypeError('Network lost');
      },
      refusal(409, 'concurrency-conflict'),
      refusal(403),
    ];
    await open(`/rooms/${R1}`, createBookingRouter);

    const nameInput = within(panel()).getByLabelText<HTMLInputElement>('Room name');
    fireEvent.change(nameInput, { target: { value: 'A 101 draft' } });
    fireEvent.click(within(panel()).getByRole('button', { name: 'Save changes' }));
    await settle();

    expect(within(panel()).getByText('Could not save the room')).toBeTruthy();
    expect(nameInput.value).toBe('A 101 draft');

    fireEvent.click(within(panel()).getByRole('button', { name: 'Save changes' }));
    await settle();
    expect(within(panel()).getByText('Somebody changed this room')).toBeTruthy();
    expect(nameInput.value).toBe('A 101 draft');

    fireEvent.click(within(panel()).getByRole('button', { name: 'Save changes' }));
    await settle();
    expect(within(panel()).getByText('You no longer have access to this')).toBeTruthy();
    expect(nameInput.value).toBe('A 101 draft');
  });

  it('opens a current reservation in Reservations when clicked', async () => {
    const { router } = await open(`/rooms/${R1}`, createBookingRouter);
    const navSpy = vi.spyOn(router, 'navigate').mockResolvedValue(undefined);

    const stayButton = within(panel()).getAllByRole('button').find((btn) => btn.textContent?.includes('2 nights'))!;
    fireEvent.click(stayButton);

    expect(navSpy).toHaveBeenCalledWith(
      expect.objectContaining({
        to: '/reservations/$reservationId',
        params: { reservationId: 's1' },
      }),
    );
    // The application goes there itself: what it holds, and what is being typed, is not built again.
    expect(navSpy).not.toHaveBeenCalledWith(expect.objectContaining({ reloadDocument: true }));
  });
});

describe('a room that somebody else changed', () => {
  const press = async (name: string) => {
    fireEvent.click(within(panel()).getByRole('button', { name }));
    await settle();
  };
  const name = () => within(panel()).getByLabelText<HTMLInputElement>('Room name');
  const type = (value: string) => fireEvent.change(name(), { target: { value } });
  const change = (to: Partial<Room>) => {
    roomsList = roomsList.map((room) => (room.roomId === R1 ? { ...room, ...to } : room));
  };
  const conflict = (to: Partial<Room>) => () => {
    change(to);
    return refusal(409, 'concurrency-conflict');
  };

  it('shows the present value beside the typed one, until that one is taken', async () => {
    answers = [conflict({ name: 'Theirs' })];
    await open(`/rooms/${R1}`, createBookingRouter);
    type('Mine');
    await press('Save changes');

    expect(within(panel()).getByText('Present value: Theirs')).toBeTruthy();
    expect(name().value).toBe('Mine');

    await press('Use present values');

    expect(name().value).toBe('Theirs');
    expect(within(panel()).queryByText('Somebody changed this room')).toBeNull();
    expect(writes).toHaveLength(1);
  });

  it('keeps the comparison after a save that failed, until the present values are taken', async () => {
    answers = [conflict({ name: 'Theirs' }), refusal(500)];
    await open(`/rooms/${R1}`, createBookingRouter);
    type('Mine');
    await press('Save changes');
    await press('Save changes');

    expect(within(panel()).getByText('Could not save the room')).toBeTruthy();
    expect(within(panel()).getByText('Present value: Theirs')).toBeTruthy();

    await press('Use present values');

    expect(name().value).toBe('Theirs');
    expect(within(panel()).queryByText('Present value: Theirs')).toBeNull();
    expect(within(panel()).queryByText('Could not save the room')).toBeNull();
  });

  it('gives the focus to the heading when the form goes with a room taken out of use', async () => {
    answers = [conflict({ status: 'Inactive' })];
    await open(`/rooms/${R1}`, createBookingRouter);
    await press('Take out of use');
    within(panel()).getByRole('button', { name: 'Take room out of use' }).focus();
    await press('Take room out of use');

    expect(within(panel()).queryByRole('button', { name: 'Save changes' })).toBeNull();
    expect(document.activeElement?.hasAttribute('data-workspace-header-title')).toBe(true);
  });

  it('closes the question of taking out of use, which has to be asked again', async () => {
    answers = [conflict({ capacity: 3 })];
    await open(`/rooms/${R1}`, createBookingRouter);
    await press('Take out of use');
    await press('Take room out of use');

    expect(within(panel()).queryByRole('button', { name: 'Keep room' })).toBeNull();
    expect(within(panel()).getByText('Look at the present state and confirm again.')).toBeTruthy();
    expect(writes).toHaveLength(1);
  });

  it('keeps what was typed readable for a room taken out of use, and cannot save it', async () => {
    answers = [
      () => {
        change({ status: 'Inactive' });
        return refusal(409, 'room.inactive');
      },
    ];
    await open(`/rooms/${R1}`, createBookingRouter);
    type('Mine');
    await press('Save changes');

    expect(within(panel()).getByText('It cannot be saved. What you typed is still here.')).toBeTruthy();
    expect(within(panel()).getByText('Present value: A 101')).toBeTruthy();
    expect(name().value).toBe('Mine');
    expect(within(panel()).getByRole<HTMLButtonElement>('button', { name: 'Save changes' }).disabled).toBe(true);
    expect(within(panel()).queryByRole('button', { name: 'Take out of use' })).toBeNull();
  });
});

describe('taking a room out of use', () => {
  it('waits for reservations to load before enabling Take out of use', async () => {
    let release!: () => void;
    staysGate = () =>
      new Promise<void>((resolve) => {
        release = resolve;
      });
    await open(`/rooms/${R1}`, createBookingRouter);

    const take = within(panel()).getByRole<HTMLButtonElement>('button', { name: 'Take out of use' });
    expect(take.disabled).toBe(true);

    await act(async () => {
      release();
    });
    await settle();

    expect(take.disabled).toBe(false);
  });

  it('counts unconfirmed reservations across all pages of the read', async () => {
    staysByRoom[R1] = [
      ...Array.from({ length: 98 }, (_, i) => stayRow(`c${i}`, R1, 'Confirmed')),
      stayRow('p1', R1, 'Pending'),
      stayRow('p2', R1, 'Pending'),
      stayRow('c99', R1, 'Confirmed'),
      stayRow('p3', R1, 'Pending'),
    ];
    await open(`/rooms/${R1}`, createBookingRouter);

    fireEvent.click(within(panel()).getByRole('button', { name: 'Take out of use' }));
    await settle();

    expect(within(panel()).getByText(/3 reservations are not confirmed\./)).toBeTruthy();
  });

  it('still allows taking out of use when reservations cannot be read', async () => {
    staysReadFails = true;
    const { router } = await open(`/rooms/${R1}`, createBookingRouter);

    expect(
      within(panel()).getByText('It is not known whether the room has reservations. Confirmed ones stay valid.'),
    ).toBeTruthy();

    fireEvent.click(within(panel()).getByRole('button', { name: 'Take out of use' }));
    await settle();
    fireEvent.click(within(panel()).getByRole('button', { name: 'Take room out of use' }));
    await settle();

    expect(writes).toEqual([
      { path: '/room-management/rooms/deactivate', body: { operationId: expect.any(String), version: 'v-r1', hotelId: A, roomId: R1 } },
    ]);
    expect(router.latestLocation.pathname).toBe('/rooms');
    expect(screen.getByText('Room taken out of use: A 101')).toBeTruthy();
  });

  it('keeps the panel open with done-but-unread when list refetch fails after deactivation, and Try again only reads', async () => {
    answers = [
      () => {
        roomsList = roomsList.map((room) => (room.roomId === R1 ? { ...room, status: 'Inactive' } : room));
        roomsReadFails = 500;
        return { body: {} };
      },
    ];
    const { router } = await open(`/rooms/${R1}`, createBookingRouter);

    fireEvent.click(within(panel()).getByRole('button', { name: 'Take out of use' }));
    await settle();
    fireEvent.click(within(panel()).getByRole('button', { name: 'Take room out of use' }));
    await settle();

    expect(router.latestLocation.pathname).toBe(`/rooms/${R1}`);
    expect(within(panel()).getByText('Done, but the present state could not be read')).toBeTruthy();
    expect(within(panel()).queryByRole('button', { name: 'Take room out of use' })).toBeNull();
    expect(within(panel()).queryByRole('button', { name: 'Keep room' })).toBeNull();
    expect(within(panel()).getByRole<HTMLButtonElement>('button', { name: 'Save changes' }).disabled).toBe(true);
    expect(within(panel()).getByRole<HTMLButtonElement>('button', { name: 'Take out of use' }).disabled).toBe(true);
    expect(screen.queryByRole('button', { name: /A 101/ })).toBeNull();
    expect(writes).toHaveLength(1);

    roomsReadFails = false;
    fireEvent.click(within(panel()).getByRole('button', { name: 'Try again' }));
    await settle();

    expect(writes).toHaveLength(1);
    expect(router.latestLocation.pathname).toBe('/rooms');
  });

  it('leaves the question open on double-click without deactivating', async () => {
    await open(`/rooms/${R1}`, createBookingRouter);

    const pointer = { detail: 1, clientX: 10, clientY: 100 };
    fireEvent.click(within(panel()).getByRole('button', { name: 'Take out of use' }), pointer);
    fireEvent.click(within(panel()).getByRole('button', { name: 'Take room out of use' }), pointer);
    await settle();

    expect(writes).toHaveLength(0);
    expect(within(panel()).getByRole('button', { name: 'Keep room' })).toBeTruthy();
  });

  it('shows failure on a lost answer and handles room.inactive meanwhile', async () => {
    answers = [
      () => {
        throw new TypeError('Failed to fetch');
      },
      () => {
        roomsList = roomsList.map((room) => (room.roomId === R1 ? { ...room, status: 'Inactive' } : room));
        return refusal(409, 'room.inactive');
      },
    ];
    await open(`/rooms/${R1}`, createBookingRouter);

    fireEvent.click(within(panel()).getByRole('button', { name: 'Take out of use' }));
    await settle();
    fireEvent.click(within(panel()).getByRole('button', { name: 'Take room out of use' }));
    await settle();

    expect(within(panel()).getByText('Could not take the room out of use')).toBeTruthy();

    fireEvent.click(within(panel()).getByRole('button', { name: 'Take room out of use' }));
    await settle();

    expect(within(panel()).getByText('This room was just taken out of use')).toBeTruthy();
  });

  it('shows no longer allowed when reading the room list returns 403', async () => {
    roomsReadFails = 403;
    await open('/rooms', createBookingRouter);

    expect(screen.getByText('You no longer have access to this')).toBeTruthy();
  });
});

describe('a failed action on a room that was left', () => {
  /** An answer that comes when the test says so. */
  const later = () => {
    let answer!: (reply: { status?: number; body: unknown }) => void;
    answers.push(() => new Promise((done) => (answer = done)));
    return async (reply: { status?: number; body: unknown }) => {
      await act(async () => answer(reply as never));
      await settle();
    };
  };
  const click = async (name: string) => {
    fireEvent.click(within(panel()).getByRole('button', { name }), { detail: 1 });
    await settle();
  };
  const name = (value: string) =>
    fireEvent.change(within(panel()).getByLabelText('Room name'), { target: { value } });

  it.each([
    ['500', 500, undefined],
    ['a refused field', 409, 'room.name-too-long'],
    ['a change by somebody', 409, 'concurrency-conflict'],
  ])('tells a save above the list, with the name the room had: %s', async (_, status, code) => {
    const { router } = await open(`/rooms/${R1}`, createBookingRouter);
    const answer = later();
    name('A 111');
    await click('Save changes');
    await act(() => router.navigate({ to: '/rooms/$roomId', params: { roomId: R2 } }));
    await settle();

    await answer(refusal(status, code) as never);

    expect(toldFailures()).toEqual(['Could not save the roomA 101']);
    expect(panel().textContent).not.toContain('Could not save');
    expect(within(panel()).getByLabelText<HTMLInputElement>('Room name').value).toBe('A 1000');
  });

  it('tells nothing about a room that was saved or taken out of use after its panel was left', async () => {
    const { router } = await open(`/rooms/${R1}`, createBookingRouter);
    const saved = later();
    name('A 111');
    await click('Save changes');
    await act(() => router.navigate({ to: '/rooms/$roomId', params: { roomId: R2 } }));
    await settle();
    await saved({ body: {} });

    const taken = later();
    await act(() => new Promise((done) => setTimeout(done, 800)));
    await click('Take out of use');
    await act(() => new Promise((done) => setTimeout(done, 800)));
    await click('Take room out of use');
    await act(() => router.navigate({ to: '/reservations' }));
    await taken({ body: {} });

    expect(toldFailures()).toEqual([]);
    expect(router.latestLocation.pathname).toBe('/reservations');
  });

  it('tells a failed adding with the typed name', async () => {
    const { router } = await open('/rooms/new', createBookingRouter);
    const answer = later();
    name('A 500');
    await click('Add room');
    await act(() => router.navigate({ to: '/rooms' }));

    await answer({ status: 500, body: {} });

    expect(toldFailures()).toEqual(['Could not save the roomA 500']);
  });

  it('keeps the new room panel that is open now when an earlier adding is done', async () => {
    const { router } = await open('/rooms/new', createBookingRouter);
    const answer = later();
    name('A 500');
    await click('Add room');
    await act(() => router.navigate({ to: '/rooms' }));
    await settle();
    await act(() => router.navigate({ to: '/rooms/$roomId', params: { roomId: 'new' } }));
    await settle();
    name('A 600');

    await answer({ body: {} });

    expect(router.latestLocation.pathname).toBe('/rooms/new');
    expect(within(panel()).getByLabelText<HTMLInputElement>('Room name').value).toBe('A 600');
    expect(toldFailures()).toEqual([]);
  });

  it('tells a failed taking out of use', async () => {
    const { router } = await open(`/rooms/${R2}`, createBookingRouter);
    const answer = later();
    await click('Take out of use');
    await act(() => new Promise((done) => setTimeout(done, 800)));
    await click('Take room out of use');
    await act(() => router.navigate({ to: '/rooms' }));

    await answer({ status: 500, body: {} });

    expect(toldFailures()).toEqual(['Could not take the room out of useA 1000']);
  });

  it('stands only above the button while the panel is open', async () => {
    answers = [refusal(500)];
    await open(`/rooms/${R1}`, createBookingRouter);
    name('A 111');
    await click('Save changes');

    expect(within(panel()).getByText('Could not save the room')).toBeTruthy();
    expect(toldFailures()).toEqual([]);
  });
});

/** A write that is done, and after which the room list cannot be read. */
const doneButUnreadable = () => {
  answers = [
    (sent) => {
      if (sent.name === undefined) {
        roomsList = roomsList.map((room) => (room.roomId === sent.roomId ? { ...room, status: 'Inactive' } : room));
      } else {
        roomsList = [...roomsList, { ...(sent as unknown as Room), status: 'Active' }];
      }
      roomsReadFails = 500;
      return { body: {} };
    },
  ];
};

/** "Try again" with a reading that is answered when the test says so. */
const readSlowly = async () => {
  let release!: () => void;
  roomsGate = new Promise((done) => (release = done));
  roomsReadFails = false;
  // Only a new reading of the list can bring this.
  roomsList = roomsList.map((room) => (room.roomId === R2 ? { ...room, name: 'A 1001' } : room));
  fireEvent.click(within(panel()).getByRole('button', { name: 'Try again' }), { detail: 1, clientY: 600 });
  await settle();

  return async () => {
    await act(async () => release());
    await settle();
  };
};

const openPanel = () =>
  within(document.querySelector<HTMLElement>('[data-workspace-surface="secondary"]:not([inert])')!);
const listed = (name: string) =>
  [...document.querySelectorAll('[data-workspace-surface="primary"] button')].some((one) =>
    one.textContent!.startsWith(name),
  );

describe.each([
  {
    action: 'Add room',
    at: '/rooms/new',
    async press() {
      fireEvent.change(within(panel()).getByLabelText('Room name'), { target: { value: 'A 505' } });
      fireEvent.click(within(panel()).getByRole('button', { name: 'Add room' }), { detail: 1, clientY: 100 });
      await settle();
    },
    /** Where the panel goes when the reading succeeds. */
    after: () => `/rooms/${writes[0]!.body.roomId as string}`,
  },
  {
    action: 'Take out of use',
    at: `/rooms/${R1}`,
    async press() {
      fireEvent.click(within(panel()).getByRole('button', { name: 'Take out of use' }), { detail: 1, clientY: 100 });
      await settle();
      fireEvent.click(within(panel()).getByRole('button', { name: 'Take room out of use' }), { detail: 1, clientY: 300 });
      await settle();
    },
    after: () => '/rooms',
  },
])('"Try again" after "$action"', ({ at, press, after }) => {
  const upToDate = () => listed('A 1001');
  const unread = async () => {
    const { view, router } = await open(at, createBookingRouter);
    doneButUnreadable();
    await press();
    expect(within(panel()).getByText('Done, but the present state could not be read')).toBeTruthy();

    const release = await readSlowly();
    expect(upToDate()).toBe(false);

    return { view, router, release };
  };

  it('changes the panel when it was not left', async () => {
    const { router, release } = await unread();

    await release();

    expect(router.latestLocation.pathname).toBe(after());
    expect(upToDate()).toBe(true);
    expect(writes).toHaveLength(1);
  });

  it('opens and closes nothing when the panel was left, and still reads the list', async () => {
    const { router, release } = await unread();
    await act(() => router.navigate({ to: '/rooms' }));
    await settle();

    await release();

    expect(router.latestLocation.pathname).toBe('/rooms');
    expect(upToDate()).toBe(true);
  });

  it('leaves alone a panel that was left and opened again', async () => {
    const { router, release } = await unread();
    await act(() => router.navigate({ to: '/rooms' }));
    await settle();
    await act(() => router.navigate({ to: at }));
    await settle();
    const name = () => openPanel().queryByLabelText<HTMLInputElement>('Room name');
    if (at === '/rooms/new') {
      fireEvent.change(name()!, { target: { value: 'B 7' } });
    }

    await release();

    expect(router.latestLocation.pathname).toBe(at);
    if (at === '/rooms/new') {
      expect(name()!.value).toBe('B 7');
    }
  });
});

describe('"Try again" when the layout changed meanwhile', () => {
  it.each([
    ['Add room', '/rooms/new'],
    ['Take out of use', `/rooms/${R1}`],
  ])('still changes the panel after "%s"', async (action, at) => {
    const layout = resizableWindow();
    const { router } = await open(at, createBookingRouter);
    doneButUnreadable();
    if (action === 'Add room') {
      fireEvent.change(within(panel()).getByLabelText('Room name'), { target: { value: 'A 505' } });
    }
    fireEvent.click(within(panel()).getByRole('button', { name: action }), { detail: 1, clientY: 100 });
    await settle();
    if (action === 'Take out of use') {
      fireEvent.click(within(panel()).getByRole('button', { name: 'Take room out of use' }), { detail: 1, clientY: 300 });
      await settle();
    }
    const release = await readSlowly();
    await layout.becomePhone();

    await release();

    expect(router.latestLocation.pathname).toBe(
      action === 'Add room' ? `/rooms/${writes[0]!.body.roomId as string}` : '/rooms',
    );
  });
});

describe('"Try again" that another action has overtaken', () => {
  const UNREAD = 'Done, but the present state could not be read';
  const FAILED = 'Could not save the room';
  let height = 0;
  const click = async (name: string) => {
    fireEvent.click(openPanel().getByRole('button', { name }), { detail: 1, clientX: 300, clientY: (height += 100) });
    await settle();
  };
  const type = (name: string) => fireEvent.change(openPanel().getByLabelText('Room name'), { target: { value: name } });

  /** A change is saved, the list cannot be read, "Try again" reads slowly and the next save fails. */
  const overtaken = async () => {
    answers = [
      () => {
        roomsReadFails = 500;
        return { body: {} };
      },
      refusal(500),
    ];
    await open(`/rooms/${R1}`, createBookingRouter);
    type('A 101 bis');
    await click('Save changes');
    const release = await readSlowly();
    type('A 101 ter');
    await click('Save changes');
    expect(openPanel().getByText(FAILED)).toBeTruthy();

    return release;
  };

  it.each([
    ['fails', 500],
    ['succeeds', false],
  ] as const)('leaves the newer message when the reading %s', async (_, fails) => {
    const release = await overtaken();
    roomsReadFails = fails;

    await release();

    expect(openPanel().getByText(FAILED)).toBeTruthy();
    expect(openPanel().queryByText(UNREAD)).toBeNull();
  });

  it.each([
    ['is on its way', 'never' as Reply],
    ['has failed', refusal(500)],
  ])('opens nothing while or after another "Add room" %s', async (_, second) => {
    doneButUnreadable();
    answers.push(second);
    const { router } = await open('/rooms/new', createBookingRouter);
    type('A 505');
    await click('Add room');
    const release = await readSlowly();
    await click('Add room');

    await release();

    expect(writes).toHaveLength(2);
    expect(router.latestLocation.pathname).toBe('/rooms/new');
  });

  it('gives a panel that was built again the message of the failed reading', async () => {
    const layout = resizableWindow();
    doneButUnreadable();
    await open('/rooms/new', createBookingRouter);
    type('A 505');
    await click('Add room');
    const release = await readSlowly();
    await layout.becomePhone();
    roomsReadFails = 500;

    await release();

    expect(openPanel().getByText(UNREAD)).toBeTruthy();
  });
});
