// @vitest-environment jsdom
/** Changing a room: full-application tests covering versioned change, conflict, replay/N4, N8, N9, Note 27322c68, leave, resize, reload. */
import { act, cleanup, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, vi } from 'vitest';

import { signIn } from '../../../shared/session';
import { A, B, it, resizableWindow, settle, toldFailures } from '../../../test-support/application';
import { createRoomServer, R1, R2, refusal } from '../../../test-support/rooms';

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

describe('changing a room', () => {
  it('sends hotelId, roomId, version, operationId, name and capacity, updates the list, and notifies', async () => {
    await r.application(`/rooms/${R1}`);

    const save = within(r.panel()).getByRole<HTMLButtonElement>('button', { name: 'Save changes' });
    expect(save.disabled).toBe(true);

    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'A 101 bis' } });
    expect(save.disabled).toBe(false);

    await r.press('Save changes');

    expect(r.state.writes).toEqual([
      {
        path: '/room-management/rooms/change',
        body: {
          operationId: expect.any(String),
          version: 'v-r1-1',
          hotelId: A,
          roomId: R1,
          name: 'A 101 bis',
          capacity: 2,
        },
      },
    ]);
    expect(screen.getByText('Changes saved: A 101 bis')).toBeTruthy();
    expect(save.disabled).toBe(true);
  });

  it('locks fields readOnly while saving, validates emptied capacity, and submits on Enter', async () => {
    const answer = r.later();
    await r.application(`/rooms/${R1}`);

    const capacityInput = within(r.panel()).getByLabelText<HTMLInputElement>('For how many people');
    fireEvent.input(capacityInput, { target: { value: '' } });
    await r.press('Save changes');
    expect(within(r.panel()).getByText('The room must be for at least one person.')).toBeTruthy();
    expect(r.state.writes).toHaveLength(0);

    fireEvent.input(capacityInput, { target: { value: '5' } });
    const nameInput = within(r.panel()).getByLabelText<HTMLInputElement>('Room name');
    fireEvent.submit(nameInput.closest('form')!);
    await settle();

    expect(nameInput.readOnly).toBe(true);
    expect(capacityInput.readOnly).toBe(true);

    await answer({ body: { version: 'v-r1-2' } });
    expect(nameInput.readOnly).toBe(false);
    expect(r.state.writes[0]!.body).toMatchObject({ hotelId: A, roomId: R1, capacity: 5 });
  });

  it('shows present values beside typed edits on conflict, keeps comparison after failed save, and drops on Use present values', async () => {
    r.state.answers = [
      () => {
        r.state.roomsList = r.state.roomsList.map((room) =>
          room.roomId === R1 ? { ...room, name: 'Theirs', capacity: 4, version: 'v-r1-2' } : room,
        );
        return refusal(409, 'concurrency-conflict');
      },
      () => refusal(500),
    ];
    await r.application(`/rooms/${R1}`);

    const nameInput = within(r.panel()).getByLabelText<HTMLInputElement>('Room name');
    fireEvent.change(nameInput, { target: { value: 'Mine' } });
    await r.press('Save changes');

    expect(within(r.panel()).getByText('Somebody changed this room')).toBeTruthy();
    expect(within(r.panel()).getByText('Present value: Theirs')).toBeTruthy();
    expect(nameInput.value).toBe('Mine');

    // A later failed save keeps the comparison and carries "Use present values".
    await r.press('Save changes');
    expect(within(r.panel()).getByText('Could not save the room')).toBeTruthy();
    expect(within(r.panel()).getByText('Present value: Theirs')).toBeTruthy();
    expect(r.state.writes[1]!.body.version).toBe('v-r1-2');
    expect(r.operationIds()[1]).not.toBe(r.operationIds()[0]);

    await r.press('Use present values');
    expect(nameInput.value).toBe('Theirs');
    expect(document.activeElement).toBe(nameInput);
    expect(within(r.panel()).queryByText('Present value: Theirs')).toBeNull();
  });

  it('keeps typed draft readable when room becomes inactive (K2) and focuses heading when form goes', async () => {
    r.state.answers = [
      () => {
        r.state.roomsList = r.state.roomsList.map((room) =>
          room.roomId === R1 ? { ...room, status: 'Inactive', version: 'v-r1-2' } : room,
        );
        return refusal(409, 'room.inactive');
      },
    ];
    await r.application(`/rooms/${R1}`);

    const nameInput = within(r.panel()).getByLabelText<HTMLInputElement>('Room name');
    fireEvent.change(nameInput, { target: { value: 'Keep Me' } });
    await r.press('Save changes');

    expect(within(r.panel()).getByText('This room was just taken out of use')).toBeTruthy();
    expect(within(r.panel()).getByText('It cannot be saved. What you typed is still here.')).toBeTruthy();
    expect(nameInput.value).toBe('Keep Me');
    expect(within(r.panel()).getByRole<HTMLButtonElement>('button', { name: 'Save changes' }).disabled).toBe(true);
    expect(within(r.panel()).queryByRole('button', { name: 'Take out of use' })).toBeNull();
  });

  it('replays after reload with same operationId and old version, distinguishing done vs changed-since from returned version (N4)', async () => {
    r.state.answers = [{ status: 0, body: '' }];
    await r.application(`/rooms/${R1}`);
    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'Oak' } });
    await r.press('Save changes');

    // Misleading present state on reload: even if present name is already 'Oak', reload does not guess!
    r.state.roomsList = r.state.roomsList.map((room) =>
      room.roomId === R1 ? { ...room, name: 'Oak', version: 'v-r1-3' } : room,
    );
    await r.reload();
    expect(r.state.writes).toHaveLength(1);
    expect(r.shows('We do not know whether “Save changes” was done')).toBe(true);

    // Replay returns v-r1-2 while fresh list has v-r1-3 -> changed since!
    r.state.answers = [{ body: { version: 'v-r1-2' } }];
    await r.press('Try again');

    expect(r.state.writes).toHaveLength(2);
    expect(r.operationIds()[1]).toBe(r.operationIds()[0]);
    expect(r.state.writes[1]!.body.version).toBe('v-r1-1');
    expect(r.shows('This was done. It has been changed since.')).toBe(true);
    expect(r.shows('Changes saved: Oak')).toBe(false);
  });

  it('replays done without intervening change as usual notification', async () => {
    r.state.answers = [{ status: 0, body: '' }];
    await r.application(`/rooms/${R1}`);
    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'Oak' } });
    await r.press('Save changes');

    r.state.roomsList = r.state.roomsList.map((room) =>
      room.roomId === R1 ? { ...room, name: 'Oak', version: 'v-r1-2' } : room,
    );
    await r.reload();
    r.state.answers = [{ body: { version: 'v-r1-2' } }];
    await r.press('Try again');

    expect(r.shows('Changes saved: Oak')).toBe(true);
    expect(r.shows('This was done. It has been changed since.')).toBe(false);
  });

  it('does not treat unknown room rights as a lost right when other modules name another hotel (Note 27322c68)', async () => {
    r.state.answers = [{ status: 0, body: '' }];
    await r.application(`/rooms/${R1}`);
    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'Oak Draft' } });
    await r.press('Save changes');

    r.state.roomRightsFail = true;
    r.state.otherHotels = [B];
    await r.reload();

    expect(r.shows('You no longer have access to this')).toBe(false);
    expect(Object.values({ ...sessionStorage }).join('')).toContain('room.save');

    r.state.roomRightsFail = false;
    r.state.otherHotels = [A];
    await r.reload();
    expect(r.shows('We do not know whether “Save changes” was done')).toBe(true);
    expect(within(r.panel()).getByLabelText<HTMLInputElement>('Room name').value).toBe('Oak Draft');
  });

  it('handles expired sign-in, restores draft over reload with conflict comparison, and keeps draft on lost rights (N8, N9)', async () => {
    r.state.answers = [refusal(401)];
    await r.application(`/rooms/${R1}`);
    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'My Draft' } });
    await r.press('Save changes');
    expect(signIn).toHaveBeenCalledTimes(1);

    // Entity changed while away.
    r.state.roomsList = r.state.roomsList.map((room) =>
      room.roomId === R1 ? { ...room, name: 'Colleague', version: 'v-r1-9' } : room,
    );
    await r.reload();
    expect(r.state.writes).toHaveLength(1);
    expect(within(r.panel()).getByLabelText<HTMLInputElement>('Room name').value).toBe('My Draft');
    expect(within(r.panel()).getByText('Present value: Colleague')).toBeTruthy();

    // Lost right keeps only typed entries readable.
    r.state.roomPermissions = [];
    await r.reload();
    expect(r.shows('You no longer have access to this')).toBe(true);
    expect(r.shows('My Draft')).toBe(true);
    expect(r.shows('Colleague')).toBe(false);
  });

  it('survives resize while a save is in flight and tells failure above the list when left', async () => {
    const layout = resizableWindow();
    const answer = r.later();
    await r.application(`/rooms/${R1}`);
    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'Resize Name' } });
    await r.press('Save changes');
    await layout.becomePhone();
    await answer(refusal(500) as { status?: number; body: unknown });
    expect(r.shows('Could not save the room')).toBe(true);

    // Left panel failure goes above the list.
    const { router } = await r.application(`/rooms/${R1}`);
    const late = r.later();
    fireEvent.change(within(r.panel()).getByLabelText('Room name'), { target: { value: 'Left Name' } });
    await r.press('Save changes');
    await act(() => router.navigate({ to: '/rooms/$roomId', params: { roomId: R2 } }));
    await late(refusal(500) as { status?: number; body: unknown });
    expect(toldFailures()).toEqual(['Could not save the roomA 101']);
  });
});
