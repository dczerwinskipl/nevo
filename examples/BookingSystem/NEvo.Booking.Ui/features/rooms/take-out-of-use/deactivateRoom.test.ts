// @vitest-environment jsdom
/** Taking a room out of use: full-application tests covering versioned deactivate, renewed confirmation, replay, leave, resize, reload. */
import { act, cleanup, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, vi } from 'vitest';

import { signIn } from '../../../shared/session';
import { A, it, resizableWindow, settle, toldFailures } from '../../../test-support/application';
import { createRoomServer, R1, R2, refusal, stayRow } from '../../../test-support/rooms';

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

describe('taking a room out of use', () => {
  it('waits for reservations to load, counts unconfirmed across pages, and deactivates with hotelId, roomId, version and operationId', async () => {
    let releaseStays!: () => void;
    r.state.staysGate = () => new Promise<void>((resolve) => (releaseStays = resolve));
    r.state.staysByRoom[R1] = Array.from({ length: 22 }, (_, i) =>
      stayRow(`s-${i}`, R1, i < 3 ? 'Pending' : 'Confirmed'),
    );

    const { router } = await r.application(`/rooms/${R1}`);
    expect(within(r.panel()).getByRole<HTMLButtonElement>('button', { name: 'Take out of use' }).disabled).toBe(true);

    await act(async () => releaseStays());
    await settle();

    await r.press('Take out of use');
    expect(within(r.panel()).getByText(/3 reservations are not confirmed/)).toBeTruthy();

    await r.press('Take room out of use');
    expect(r.state.writes).toEqual([
      {
        path: '/room-management/rooms/deactivate',
        body: { operationId: expect.any(String), version: 'v-r1-1', hotelId: A, roomId: R1 },
      },
    ]);
    expect(router.latestLocation.pathname).toBe('/rooms');
    expect(screen.getByText('Room taken out of use: A 101')).toBeTruthy();
  });

  it('still allows taking out of use when reservations cannot be read', async () => {
    r.state.staysReadFails = true;
    await r.application(`/rooms/${R2}`);

    await r.press('Take out of use');
    await r.press('Take room out of use');
    expect(r.state.writes).toHaveLength(1);
    expect(screen.getByText('Room taken out of use: A 1000')).toBeTruthy();
  });

  it('closes the destructive confirmation question on concurrency-conflict and requires renewing it with the new version', async () => {
    r.state.answers = [
      () => {
        r.state.roomsList = r.state.roomsList.map((room) =>
          room.roomId === R2 ? { ...room, name: 'A 1000 bis', version: 'v-r2-2' } : room,
        );
        return refusal(409, 'concurrency-conflict');
      },
    ];
    await r.application(`/rooms/${R2}`);

    await r.press('Take out of use');
    await r.press('Take room out of use');

    expect(within(r.panel()).queryByRole('button', { name: 'Keep room' })).toBeNull();
    expect(within(r.panel()).getByText('Look at the present state and confirm again.')).toBeTruthy();
    expect(r.state.writes).toHaveLength(1);

    await r.press('Take out of use');
    await r.press('Take room out of use');
    expect(r.state.writes).toHaveLength(2);
    expect(r.state.writes[1]!.body.version).toBe('v-r2-2');
    expect(r.operationIds()[1]).not.toBe(r.operationIds()[0]);
    expect(screen.getByText('Room taken out of use: A 1000 bis')).toBeTruthy();
  });

  it('gives focus to the heading when the form goes with a room taken out of use meanwhile', async () => {
    r.state.answers = [
      () => {
        r.state.roomsList = r.state.roomsList.map((room) =>
          room.roomId === R2 ? { ...room, status: 'Inactive', version: 'v-r2-2' } : room,
        );
        return refusal(409, 'room.inactive');
      },
    ];
    await r.application(`/rooms/${R2}`);

    await r.press('Take out of use');
    await r.press('Take room out of use');

    expect(within(r.panel()).getByText('This room was just taken out of use')).toBeTruthy();
    expect(document.activeElement?.hasAttribute('data-workspace-header-title')).toBe(true);
  });

  it('replays an unfinished deactivation after reload with same operationId and old version, and handles 401', async () => {
    r.state.answers = [refusal(401)];
    await r.application(`/rooms/${R2}`);

    await r.press('Take out of use');
    await r.press('Take room out of use');
    expect(signIn).toHaveBeenCalledTimes(1);

    await r.reload();
    expect(r.state.writes).toHaveLength(1);
    expect(r.shows('We do not know whether “Take out of use” was done')).toBe(true);

    r.state.answers = [{ body: { version: 'v-r2-2' } }];
    r.state.roomsList = r.state.roomsList.map((room) =>
      room.roomId === R2 ? { ...room, status: 'Inactive', version: 'v-r2-2' } : room,
    );
    await r.press('Try again');

    expect(r.state.writes).toHaveLength(2);
    expect(r.operationIds()[1]).toBe(r.operationIds()[0]);
    expect(r.state.writes[1]!.body.version).toBe('v-r2-1');
    expect(r.shows('Room taken out of use: A 1000')).toBe(true);
  });

  it('waits when room rights are unknown during an unfinished deactivation, sending nothing until rights are known (N8)', async () => {
    r.state.answers = [{ status: 0, body: '' }];
    await r.application(`/rooms/${R2}`);
    await r.press('Take out of use');
    await r.press('Take room out of use');
    expect(r.state.writes).toHaveLength(1);

    r.state.roomRightsFail = true;
    await r.reload();
    expect(r.shows('We do not know whether “Take out of use” was done')).toBe(false);
    expect(within(r.panel()).getByRole<HTMLButtonElement>('button', { name: 'Take out of use' }).disabled).toBe(true);
    expect(Object.values({ ...sessionStorage }).join('')).toContain('room.take');

    // Pressing Try again only retries reading rights (0 new writes).
    await r.press('Try again');
    expect(r.state.writes).toHaveLength(1);

    // Once rights succeed on retry, Try again of the unfinished operation appears and sends the replay.
    r.state.roomRightsFail = false;
    await r.press('Try again');
    expect(r.shows('We do not know whether “Take out of use” was done')).toBe(true);

    r.state.answers = [{ body: { version: 'v-r2-2' } }];
    r.state.roomsList = r.state.roomsList.map((room) =>
      room.roomId === R2 ? { ...room, status: 'Inactive', version: 'v-r2-2' } : room,
    );
    await r.press('Try again');
    expect(r.state.writes).toHaveLength(2);
    expect(r.operationIds()[1]).toBe(r.operationIds()[0]);
  });

  it('does not move the user who went elsewhere on late done (K4)', async () => {
    const { router } = await r.application(`/rooms/${R2}`);
    const answer = r.later();
    await r.press('Take out of use');
    await r.press('Take room out of use');
    await act(() => router.navigate({ to: '/rooms/$roomId', params: { roomId: R1 } }));
    await settle();

    r.state.roomsList = r.state.roomsList.map((room) =>
      room.roomId === R2 ? { ...room, status: 'Inactive', version: 'v-r2-2' } : room,
    );
    await answer({ body: { version: 'v-r2-2' } });

    expect(r.at()).toBe(`/rooms/${R1}`);
    expect(toldFailures()).toEqual([]);
  });

  it('keeps the panel open with done-but-unread when list refetch fails, and closes on Try again even after resize', async () => {
    const layout = resizableWindow();
    r.state.answers = [
      () => {
        r.state.roomsList = r.state.roomsList.map((room) =>
          room.roomId === R2 ? { ...room, status: 'Inactive', version: 'v-r2-2' } : room,
        );
        r.state.roomsReadFails = 500;
        return { body: { version: 'v-r2-2' } };
      },
    ];
    await r.application(`/rooms/${R2}`);

    await r.press('Take out of use');
    await r.press('Take room out of use');
    expect(within(r.panel()).getByText('Done, but the present state could not be read')).toBeTruthy();

    const release = r.holdRooms();
    r.state.roomsReadFails = false;
    await r.press('Try again');
    await layout.becomePhone();
    await release();

    expect(r.at()).toBe('/rooms');
    expect(r.state.writes).toHaveLength(1);
  });

  it('done-but-unread Try again does not close another panel when the user navigated away', async () => {
    r.state.answers = [
      () => {
        r.state.roomsList = r.state.roomsList.map((room) =>
          room.roomId === R2 ? { ...room, status: 'Inactive', version: 'v-r2-2' } : room,
        );
        r.state.roomsReadFails = 500;
        return { body: { version: 'v-r2-2' } };
      },
    ];
    const { router } = await r.application(`/rooms/${R2}`);
    await r.press('Take out of use');
    await r.press('Take room out of use');

    const release = r.holdRooms();
    r.state.roomsReadFails = false;
    await r.press('Try again');
    await act(() => router.navigate({ to: '/rooms/$roomId', params: { roomId: R1 } }));
    await settle();

    await release();

    expect(r.at()).toBe(`/rooms/${R1}`);
  });

  it('tells a failed taking out of use above the list when left', async () => {
    const { router } = await r.application(`/rooms/${R2}`);
    const answer = r.later();
    await r.press('Take out of use');
    await r.press('Take room out of use');
    await act(() => router.navigate({ to: '/rooms' }));

    await answer(refusal(500) as { status?: number; body: unknown });
    expect(toldFailures()).toEqual(['Could not take the room out of useA 1000']);
  });
});
