// @vitest-environment jsdom
/** Adding a room: full-application tests covering create, replay, S6/E2, N9, Note 10ba6ad5, Note 27322c68, leave, resize, reload. */
import { act, cleanup, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, vi } from 'vitest';

import { signIn } from '../../../shared/session';
import { A, B, it, resizableWindow, settle, toldFailures } from '../../../test-support/application';
import { createRoomServer, R1, refusal } from '../../../test-support/rooms';

vi.mock('../../../shared/session', () => ({
  currentToken: () => 'token',
  currentUserName: () => 'maria',
  signIn: vi.fn(),
  signOut: vi.fn(),
  signOutEverywhere: vi.fn(),
}));

let r: ReturnType<typeof createRoomServer>;

beforeEach(() => {
  localStorage.clear();
  vi.mocked(signIn).mockClear();
  r = createRoomServer();
});

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

describe('adding a room', () => {
  it('registers a room with hotelId, roomId and operationId, notifies, and opens its panel', async () => {
    const { router } = await r.application('/rooms/new');

    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: '  A 202  ' } });
    await r.press('Add room');

    expect(r.state.writes).toHaveLength(1);
    expect(r.state.writes[0]!.path).toBe('/room-management/rooms');
    expect(r.state.writes[0]!.body).toMatchObject({
      operationId: expect.any(String),
      roomId: expect.any(String),
      hotelId: A,
      name: 'A 202',
      capacity: 2,
    });
    const newId = r.state.writes[0]!.body.roomId as string;
    expect(router.latestLocation.pathname).toBe(`/rooms/${newId}`);
    expect(screen.getByText('Room added: A 202. It can be reserved in a moment.')).toBeTruthy();
  });

  it('submits on Enter and shows a duplicate hint while still allowing adding', async () => {
    const { router } = await r.application('/rooms/new');

    const nameInput = within(r.panel()).getByLabelText('Room name');
    fireEvent.change(nameInput, { target: { value: 'a 101' } });
    expect(within(r.panel()).getByText('A room in use already has this name. They are easy to mix up.')).toBeTruthy();

    fireEvent.submit(nameInput.closest('form')!);
    await settle();

    expect(r.state.writes).toHaveLength(1);
    expect(r.state.writes[0]!.body).toMatchObject({ hotelId: A, name: 'a 101', capacity: 2 });
    expect(router.latestLocation.pathname).toBe(`/rooms/${r.state.writes[0]!.body.roomId as string}`);
  });

  it('keeps the typed draft on definitive field refusals and sends a new operationId on retry', async () => {
    r.state.answers = [refusal(409, 'room.name-too-long'), refusal(409, 'room.invalid-capacity')];
    await r.application('/rooms/new');

    const nameInput = within(r.panel()).getByLabelText<HTMLInputElement>('Room name');
    fireEvent.change(nameInput, { target: { value: 'A 303' } });
    await r.press('Add room');

    expect(within(r.panel()).getByText('The name can have at most 100 characters.')).toBeTruthy();
    expect(nameInput.value).toBe('A 303');

    await r.press('Add room');
    expect(within(r.panel()).getByText('The room must be for at least one person.')).toBeTruthy();
    expect(nameInput.value).toBe('A 303');
    expect(r.operationIds()[1]).not.toBe(r.operationIds()[0]);
    expect(r.state.writes[1]!.body.roomId).toBe(r.state.writes[0]!.body.roomId);
  });

  it('retries with the same roomId and operationId after a lost answer, and treats matching room.already-registered as done', async () => {
    r.state.answers = [
      () => {
        throw new TypeError('Failed to fetch');
      },
      (sent) => {
        r.state.roomsList = [
          ...r.state.roomsList,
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
    const { router } = await r.application('/rooms/new');

    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'A 404' } });
    await r.press('Add room');
    expect(within(r.panel()).getByText('Could not save the room')).toBeTruthy();

    await r.press('Add room');
    expect(r.state.writes).toHaveLength(2);
    expect(r.state.writes[1]!.body.roomId).toBe(r.state.writes[0]!.body.roomId);
    expect(r.operationIds()[1]).toBe(r.operationIds()[0]);
    expect(router.latestLocation.pathname).toBe(`/rooms/${r.state.writes[0]!.body.roomId as string}`);
    expect(screen.getByText('Room added: A 404. It can be reserved in a moment.')).toBeTruthy();
  });

  it('opens the added room with the typed draft on room.already-registered, without a hidden change, and restarts sign-in on 401 (S6, V6, E2)', async () => {
    let firstId = '';
    r.state.answers = [
      (sent) => {
        firstId = sent.roomId as string;
        r.state.roomsList = [
          ...r.state.roomsList,
          { roomId: firstId, hotelId: A, name: 'B 1', capacity: 2, status: 'Active', version: 'v-b1' },
        ];
        throw new TypeError('Failed to fetch');
      },
      () => refusal(409, 'room.already-registered'),
      () => refusal(401),
    ];
    const { router } = await r.application('/rooms/new');

    const nameInput = within(r.panel()).getByLabelText<HTMLInputElement>('Room name');
    fireEvent.change(nameInput, { target: { value: 'B 1' } });
    await r.press('Add room');

    // User edits both name and capacity before retrying.
    fireEvent.change(nameInput, { target: { value: 'B 2' } });
    fireEvent.click(within(r.panel()).getByRole('button', { name: 'More people' }));
    await r.press('Add room');

    // No hidden /rooms/change write occurs; only the two create requests were sent with distinct operationIds.
    expect(r.state.writes).toHaveLength(2);
    expect(r.state.writes[0]!.path).toBe('/room-management/rooms');
    expect(r.state.writes[1]!).toEqual({
      path: '/room-management/rooms',
      body: { operationId: expect.any(String), roomId: firstId, hotelId: A, name: 'B 2', capacity: 3 },
    });
    expect(r.operationIds()[1]).not.toBe(r.operationIds()[0]);
    expect(router.latestLocation.pathname).toBe(`/rooms/${firstId}`);
    expect(within(r.panel()).getByText('This room was already added')).toBeTruthy();
    expect(within(r.panel()).getByText('Present value: B 1')).toBeTruthy();
    expect(within(r.panel()).getByText('Present value: 2')).toBeTruthy();
    expect(within(r.panel()).getByLabelText<HTMLInputElement>('Room name').value).toBe('B 2');
    expect(r.state.roomsList.find((x) => x.roomId === firstId)).toMatchObject({ name: 'B 1', capacity: 2 });

    // Only explicit Save changes writes, and 401 restarts sign-in (E2).
    await r.press('Save changes');
    expect(r.state.writes).toHaveLength(3);
    expect(r.state.writes[2]!).toEqual({
      path: '/room-management/rooms/change',
      body: { operationId: expect.any(String), version: 'v-b1', hotelId: A, roomId: firstId, name: 'B 2', capacity: 3 },
    });
    expect(signIn).toHaveBeenCalledTimes(1);
  });

  it('gives a kept Add draft a new roomId after Try again finds the first one done (Note 10ba6ad5)', async () => {
    r.state.answers = [
      (sent) => {
        r.state.roomsList = [
          ...r.state.roomsList,
          {
            roomId: sent.roomId as string,
            hotelId: A,
            name: 'First',
            capacity: 2,
            status: 'Active',
            version: 'v-first',
          },
        ];
        return { status: 0, body: '' };
      },
    ];
    await r.application('/rooms/new');
    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'First' } });
    await r.press('Add room');

    // User types a second room name and reloads.
    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'Second' } });
    await r.reload();
    expect(r.shows('We do not know whether “Add room” was done')).toBe(true);
    expect(r.state.writes).toHaveLength(1);

    // Replay returns the first room's version (equal response, no replayed flag).
    const firstId = r.state.writes[0]!.body.roomId as string;
    r.state.answers = [{ body: { version: 'v-first' } }];
    await r.press('Try again');

    expect(r.state.writes).toHaveLength(2);
    expect(r.operationIds()[1]).toBe(r.operationIds()[0]);
    expect(r.shows('Room added: First. It can be reserved in a moment.')).toBe(true);
    expect(within(r.panel()).getByLabelText<HTMLInputElement>('Room name').value).toBe('Second');

    // Adding the second room sends a brand-new roomId and operationId.
    await r.press('Add room');
    expect(r.state.writes).toHaveLength(3);
    expect(r.state.writes[2]!.body.roomId).not.toBe(firstId);
    expect(r.state.writes[2]!.body.name).toBe('Second');
    expect(r.operationIds()[2]).not.toBe(r.operationIds()[0]);
  });

  it('waits when room rights are unknown (same or other hotel), keeping draft readable and sending nothing until rights are known (N8)', async () => {
    r.state.answers = [{ status: 0, body: '' }];
    await r.application('/rooms/new');
    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'Draft Oak' } });
    await r.press('Add room');
    expect(r.state.writes).toHaveLength(1);

    // Reload when room-management/my-rights fails (500) with the same hotel: cannot send Add or Try again of the operation.
    r.state.roomRightsFail = true;
    await r.reload();

    expect(r.shows('You no longer have access to this')).toBe(false);
    expect(r.shows('We do not know whether “Add room” was done')).toBe(false);
    expect(within(r.panel()).getByLabelText<HTMLInputElement>('Room name').value).toBe('Draft Oak');
    expect(within(r.panel()).getByRole<HTMLButtonElement>('button', { name: 'Add room' }).disabled).toBe(true);
    expect(Object.values({ ...sessionStorage }).join('')).toContain('room.add');

    // Pressing Try again only retries reading rights (still 500 -> 0 new writes).
    await r.press('Try again');
    expect(r.state.writes).toHaveLength(1);

    // Also when other modules name another hotel: still not treated as lost, operation not forgotten.
    r.state.otherHotels = [B];
    await r.reload();
    expect(r.shows('You no longer have access to this')).toBe(false);
    expect(Object.values({ ...sessionStorage }).join('')).toContain('room.add');

    // Once rights succeed on retry, Try again of the unfinished operation appears and sends the replay.
    r.state.roomRightsFail = false;
    r.state.otherHotels = [A];
    await r.press('Try again');
    expect(r.shows('We do not know whether “Add room” was done')).toBe(true);
    expect(within(r.panel()).getByLabelText<HTMLInputElement>('Room name').value).toBe('Draft Oak');

    await r.press('Try again');
    expect(r.state.writes).toHaveLength(2);
    expect(r.operationIds()[1]).toBe(r.operationIds()[0]);
  });

  it('restores draft over reload and expired sign-in, never writes automatically, erases on leave, and keeps readable on lost rights (N8, N9)', async () => {
    r.state.answers = [refusal(401)];
    await r.application('/rooms/new');
    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'Draft Room' } });
    await r.press('Add room');
    expect(signIn).toHaveBeenCalledTimes(1);

    await r.reload();
    expect(r.state.writes).toHaveLength(1);
    expect(within(r.panel()).getByLabelText<HTMLInputElement>('Room name').value).toBe('Draft Room');

    // Lost right keeps typed entries readable without buttons.
    r.state.roomPermissions = ['rooms.read'];
    await r.reload();
    expect(r.shows('You no longer have access to this')).toBe(true);
    expect(r.shows('Draft Room')).toBe(true);
    expect(within(r.panel()).queryByRole('button', { name: 'Add room' })).toBeNull();

    // Leaving erases the draft from sessionStorage.
    r.state.roomPermissions = ['hotels.manage', 'rooms.manage', 'rooms.read'];
    const { router } = await r.reload();
    await act(() => router.navigate({ to: '/rooms' }));
    await settle();
    expect(Object.values({ ...sessionStorage }).join('')).not.toContain('Draft Room');
  });

  it('does not move the user who went elsewhere on late done (K4) and does not hijack a second New room panel', async () => {
    const { router } = await r.application('/rooms/new');
    const answer = r.later();
    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'First' } });
    await r.press('Add room');

    await act(() => router.navigate({ to: '/rooms/$roomId', params: { roomId: R1 } }));
    await settle();
    await act(() => router.navigate({ to: '/rooms/new' }));
    await settle();
    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'Second' } });

    r.state.roomsList = [
      ...r.state.roomsList,
      { roomId: r.state.writes[0]!.body.roomId as string, hotelId: A, name: 'First', capacity: 2, status: 'Active', version: 'v-late' },
    ];
    await answer({ body: { version: 'v-late' } });

    expect(r.at()).toBe('/rooms/new');
    expect(within(r.panel()).getByLabelText<HTMLInputElement>('Room name').value).toBe('Second');
  });

  it('tells a failed adding above the list when left', async () => {
    const { router } = await r.application('/rooms/new');
    const answer = r.later();
    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'Left Room' } });
    await r.press('Add room');
    await act(() => router.navigate({ to: '/rooms' }));

    await answer({ status: 500, body: {} });

    expect(toldFailures()).toEqual(['Could not save the roomLeft Room']);
  });

  it('done-but-unread Try again opens the new room after resize', async () => {
    const layout = resizableWindow();
    r.state.answers = [
      (sent) => {
        r.state.roomsList = [
          ...r.state.roomsList,
          { roomId: sent.roomId as string, hotelId: A, name: 'A 505', capacity: 2, status: 'Active', version: 'v-505' },
        ];
        r.state.roomsReadFails = 500;
        return { body: { version: 'v-505' } };
      },
    ];
    await r.application('/rooms/new');
    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'A 505' } });
    await r.press('Add room');
    expect(within(r.panel()).getByText('Done, but the present state could not be read')).toBeTruthy();

    const release = r.holdRooms();
    r.state.roomsReadFails = false;
    await r.press('Try again');
    await layout.becomePhone();
    await release();

    expect(r.at()).toBe(`/rooms/${r.state.writes[0]!.body.roomId as string}`);
    expect(r.state.writes).toHaveLength(1);
  });

  it('done-but-unread Try again opens nothing when the panel was left, and still reads the list', async () => {
    r.state.answers = [
      (sent) => {
        r.state.roomsList = [
          ...r.state.roomsList,
          { roomId: sent.roomId as string, hotelId: A, name: 'A 506', capacity: 2, status: 'Active', version: 'v-506' },
        ];
        r.state.roomsReadFails = 500;
        return { body: { version: 'v-506' } };
      },
    ];
    const { router } = await r.application('/rooms/new');
    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'A 506' } });
    await r.press('Add room');
    const release = r.holdRooms();
    r.state.roomsReadFails = false;
    await r.press('Try again');
    await act(() => router.navigate({ to: '/rooms' }));
    await settle();

    await release();

    expect(r.at()).toBe('/rooms');
    expect(screen.queryByRole('button', { name: /A 506/ })).not.toBeNull();
  });

  it('done-but-unread Try again leaves alone a panel that was left and opened again', async () => {
    r.state.answers = [
      (sent) => {
        r.state.roomsList = [
          ...r.state.roomsList,
          { roomId: sent.roomId as string, hotelId: A, name: 'A 507', capacity: 2, status: 'Active', version: 'v-507' },
        ];
        r.state.roomsReadFails = 500;
        return { body: { version: 'v-507' } };
      },
    ];
    const { router } = await r.application('/rooms/new');
    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'A 507' } });
    await r.press('Add room');
    const release = r.holdRooms();
    r.state.roomsReadFails = false;
    await r.press('Try again');
    await act(() => router.navigate({ to: '/rooms' }));
    await settle();
    await act(() => router.navigate({ to: '/rooms/new' }));
    await settle();
    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'Second' } });

    await release();

    expect(r.at()).toBe('/rooms/new');
    expect(within(r.panel()).getByLabelText<HTMLInputElement>('Room name').value).toBe('Second');
  });

  it('done-but-unread Try again opens nothing when overtaken by another Add room', async () => {
    r.state.answers = [
      (sent) => {
        r.state.roomsList = [
          ...r.state.roomsList,
          { roomId: sent.roomId as string, hotelId: A, name: 'A 508', capacity: 2, status: 'Active', version: 'v-508' },
        ];
        r.state.roomsReadFails = 500;
        return { body: { version: 'v-508' } };
      },
      'never',
    ];
    await r.application('/rooms/new');
    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'A 508' } });
    await r.press('Add room');
    const release = r.holdRooms();
    r.state.roomsReadFails = false;
    await r.press('Try again');
    await r.press('Add room');

    await release();

    expect(r.state.writes).toHaveLength(2);
    expect(r.at()).toBe('/rooms/new');
  });
});
