// @vitest-environment jsdom
/** Deleting a hotel: full-application tests covering versioned delete, conflict/renewed confirmation, replay, N8, leave, resize, reload. */
import { cleanup, fireEvent, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, vi } from 'vitest';

import { signIn } from '../../../shared/session';
import { A, B, it, resizableWindow, settle, toldFailures } from '../../../test-support/application';
import { C, createHotelServer, refusal } from '../../../test-support/hotels';

vi.mock('../../../shared/session', () => ({
  currentToken: () => 'token',
  currentUserName: () => 'maria',
  signIn: vi.fn(),
  signOut: vi.fn(),
  signOutEverywhere: vi.fn(),
}));

let h: ReturnType<typeof createHotelServer>;

const remove = async () => {
  await h.press('Delete hotel');
  await h.press('Delete hotel');
};

beforeEach(() => {
  localStorage.clear();
  vi.mocked(signIn).mockClear();
  h = createHotelServer();
});

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

describe('deleting a hotel', () => {
  it('takes the name from a hotel of a manager, sending hotelId, version and operationId', async () => {
    await h.application(`/hotels/${B}`);
    await remove();

    expect(h.state.writes).toEqual([
      {
        path: '/room-management/hotels/delete',
        body: { operationId: expect.any(String), hotelId: B, version: `v-${B}-1` },
      },
    ]);
    expect(h.at()).toBe(`/hotels/${B}`);
    expect(h.field().value).toBe('');
    expect(h.panel().queryByRole('button', { name: 'Delete hotel' })).toBeNull();
    expect(h.shows('Name of the hotel removed: Hotel B')).toBe(true);
  });

  it('removes the hotel from the list and closes the panel when managing all hotels', async () => {
    h.state.forAll = true;
    await h.application(`/hotels/${B}`);
    await remove();

    expect(h.at()).toBe('/hotels');
    expect(screen.queryByRole('button', { name: 'Hotel B' })).toBeNull();
    expect(h.shows('Hotel deleted: Hotel B')).toBe(true);
  });

  it('disables Delete hotel when hotel has rooms, allows trying when room count unknown, and handles hotel.has-rooms', async () => {
    await h.application(`/hotels/${A}`);
    expect(h.disabled('Delete hotel')).toBe(true);
    expect(h.shows('A hotel with rooms cannot be deleted, also when they are out of use.')).toBe(true);

    h.state.readable = [B];
    await h.reload();
    expect(h.shows('Not known')).toBe(true);
    expect(h.disabled('Delete hotel')).toBe(false);

    cleanup();
    h.state.answers.push(() => {
      h.state.rooms[B] = 1;
      return refusal(409, 'hotel.has-rooms');
    });
    await h.application(`/hotels/${B}`);
    await remove();

    expect(h.shows('This hotel cannot be deleted')).toBe(true);
    expect(h.disabled('Delete hotel')).toBe(true);
    expect(h.panel().queryByRole('button', { name: 'Keep hotel' })).toBeNull();
    expect(h.shows('1 room')).toBe(true);
  });

  it('shows the reason under Delete hotel after saving a new name following a has-rooms refusal, even when rooms are unknown', async () => {
    h.state.readable = [C];
    h.state.answers.push(refusal(409, 'hotel.has-rooms'));
    await h.application(`/hotels/${B}`);
    await remove();

    expect(h.shows('This hotel cannot be deleted')).toBe(true);
    expect(h.shows('A hotel with rooms cannot be deleted, also when they are out of use.')).toBe(false);

    h.type('Hotel B2');
    await h.press('Save name');

    expect(h.shows('This hotel cannot be deleted')).toBe(false);
    expect(h.disabled('Delete hotel')).toBe(true);
    expect(h.shows('A hotel with rooms cannot be deleted, also when they are out of use.')).toBe(true);
  });

  it('closes the destructive confirmation question on concurrency-conflict and requires renewing it', async () => {
    h.state.answers.push(() => {
      h.state.names.set(B, { name: 'Theirs', version: `v-${B}-2` });
      return refusal(409, 'concurrency-conflict');
    });
    await h.application(`/hotels/${B}`);
    await remove();

    expect(h.panel().queryByRole('button', { name: 'Keep hotel' })).toBeNull();
    expect(h.shows('Look at the present state and confirm again.')).toBe(true);
    expect(h.state.writes).toHaveLength(1);

    await remove();
    expect(h.state.writes).toHaveLength(2);
    expect(h.state.writes[1]!.body.version).toBe(`v-${B}-2`);
    expect(h.operationIds()[1]).not.toBe(h.operationIds()[0]);
    expect(h.shows('Name of the hotel removed: Theirs')).toBe(true);
  });

  it('counts 404 or deletion during conflict as deleted', async () => {
    h.state.answers.push(() => {
      h.state.names.delete(B);
      return refusal(409, 'concurrency-conflict');
    });
    await h.application(`/hotels/${B}`);
    await remove();

    expect(h.shows('Name of the hotel removed: Hotel B')).toBe(true);
    expect(h.state.writes).toHaveLength(1);
  });

  it('gives focus to the heading when the form goes after hotel disappears', async () => {
    h.state.forAll = true;
    h.state.answers.push(() => {
      h.state.names.delete(B);
      return refusal(409, 'hotel.has-rooms');
    });
    await h.application(`/hotels/${B}`);
    await remove();

    expect(h.shows('This hotel is no longer in the list')).toBe(true);
    expect(document.activeElement?.hasAttribute('data-workspace-header-title')).toBe(true);
  });

  it('replays an unfinished deletion after reload with the same operationId and old version (N5)', async () => {
    h.state.answers.push({ status: 0, body: '' });
    await h.application(`/hotels/${B}`);
    await remove();

    await h.reload();
    expect(h.state.writes).toHaveLength(1);
    expect(h.shows('We do not know whether “Delete hotel” was done')).toBe(true);

    h.state.answers.push({ body: {} });
    await h.press('Try again');

    expect(h.state.writes).toHaveLength(2);
    expect(h.operationIds()[1]).toBe(h.operationIds()[0]);
    expect(h.state.writes[1]!.body.version).toBe(`v-${B}-1`);
    expect(h.shows('Name of the hotel removed: Hotel B')).toBe(true);
  });

  it('waits when hotel rights are unknown during an unfinished deletion instead of claiming gone or forgetting it (N8)', async () => {
    h.state.answers.push({ status: 0, body: '' });
    await h.application(`/hotels/${B}`);
    await remove();

    h.state.rightsFails = true;
    await h.reload();

    expect(h.shows('This hotel is no longer in the list')).toBe(false);
    expect(h.shows('We do not know whether “Delete hotel” was done')).toBe(false);
    expect(Object.values({ ...sessionStorage }).join('')).toContain('hotel.delete');

    h.state.rightsFails = false;
    await h.press('Try again');
    expect(h.shows('We do not know whether “Delete hotel” was done')).toBe(true);
  });

  it('restarts sign-in on 401 and keeps unfinished delete over reload', async () => {
    h.state.answers.push(refusal(401));
    await h.application(`/hotels/${B}`);
    await remove();

    expect(signIn).toHaveBeenCalledTimes(1);
    await h.reload();
    expect(h.shows('We do not know whether “Delete hotel” was done')).toBe(true);
  });

  it('leaves another panel open when the user navigated away before a late done (K4)', async () => {
    h.state.forAll = true;
    const answer = h.later();
    await h.application(`/hotels/${B}`);
    await remove();
    fireEvent.click(screen.getByRole('button', { name: 'Hotel A' }), { detail: 1, clientY: 999 });
    await settle();

    h.state.names.delete(B);
    await answer({ body: {} });

    expect(h.at()).toBe(`/hotels/${A}`);
    expect(toldFailures()).toEqual([]);
  });

  it('tells a failed delete above the list when left', async () => {
    h.state.forAll = true;
    const answer = h.later();
    await h.application(`/hotels/${B}`);
    await remove();
    fireEvent.click(screen.getByRole('button', { name: 'Hotel A' }), { detail: 1, clientY: 999 });
    await settle();

    await answer(refusal(500) as { status?: number; body: unknown });

    expect(h.at()).toBe(`/hotels/${A}`);
    expect(toldFailures()).toEqual(['Could not delete the hotelHotel B']);
  });

  it('survives resize while delete is in flight', async () => {
    const layout = resizableWindow();
    const answer = h.later();
    await h.application(`/hotels/${B}`);
    await remove();

    await layout.becomePhone();
    await answer(refusal(500) as { status?: number; body: unknown });

    expect(h.shows('Could not delete the hotel')).toBe(true);
  });
});
