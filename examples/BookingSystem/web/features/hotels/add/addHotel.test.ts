// @vitest-environment jsdom
/** Adding a hotel: full-application tests covering create, replay, S6, N9, lost rights, leave, resize and reload. */
import { act, cleanup, fireEvent, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, vi } from 'vitest';

import { signIn } from '../../../shared/session';
import { A, it, resizableWindow, settle, toldFailures } from '../../../test-support/application';
import { createHotelServer, refusal } from '../../../test-support/hotels';

vi.mock('../../../shared/session', () => ({
  currentToken: () => 'token',
  currentUserName: () => 'maria',
  signIn: vi.fn(),
  signOut: vi.fn(),
  signOutEverywhere: vi.fn(),
}));

let h: ReturnType<typeof createHotelServer>;

beforeEach(() => {
  localStorage.clear();
  vi.mocked(signIn).mockClear();
  h = createHotelServer();
  h.state.forAll = true;
});

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

describe('adding a hotel', () => {
  it('adds a hotel with hotelId and operationId and opens its panel', async () => {
    await h.application('/hotels/new');
    h.type('Chestnuts');
    await h.press('Add hotel');

    expect(h.state.writes).toHaveLength(1);
    const { hotelId, operationId } = h.state.writes[0]!.body;
    expect(hotelId).toBeTruthy();
    expect(operationId).toBeTruthy();
    expect(h.at()).toBe(`/hotels/${hotelId}`);
    expect(h.field().value).toBe('Chestnuts');
    expect(h.shows('Hotel added: Chestnuts')).toBe(true);
  });

  it.each([
    ['403', refusal(403), 'You no longer have access to this', false],
    ['500', refusal(500), 'Could not save the name', true],
    ['a lost answer', { status: 0, body: '' }, 'Could not save the name', true],
    ['hotel.name-too-long', refusal(409, 'hotel.name-too-long'), 'The name can have at most 100 characters.', false],
  ])('repeats with the same hotelId after %s (same operationId only on unknown)', async (_, reply, message, sameOp) => {
    h.state.answers.push(reply);
    await h.application('/hotels/new');
    h.type('Chestnuts');
    await h.press('Add hotel');
    expect(h.shows(message)).toBe(true);
    expect(h.field().value).toBe('Chestnuts');

    await h.press('Add hotel');

    expect(h.state.writes).toHaveLength(2);
    expect(h.state.writes[1]!.body.hotelId).toBe(h.state.writes[0]!.body.hotelId);
    if (sameOp) {
      expect(h.operationIds()[1]).toBe(h.operationIds()[0]);
    } else {
      expect(h.operationIds()[1]).not.toBe(h.operationIds()[0]);
    }
    expect(h.at()).toBe(`/hotels/${h.state.writes[0]!.body.hotelId}`);
  });

  it('counts "already added" with the same name as done', async () => {
    h.state.answers.push(({ hotelId, name }) => {
      h.state.names.set(hotelId, { name: name!, version: `v-${hotelId}-1` });
      return refusal(409, 'hotel.already-added');
    });
    await h.application('/hotels/new');
    h.type('Chestnuts');
    await h.press('Add hotel');

    expect(h.state.writes).toHaveLength(1);
    expect(h.at()).toBe(`/hotels/${h.state.writes[0]!.body.hotelId}`);
  });

  it('opens the added hotel with the typed name on S6 without writing, and only Save name writes with version', async () => {
    h.state.answers.push(
      ({ hotelId }) => {
        h.state.names.set(hotelId, { name: 'Chestnuts', version: `v-${hotelId}-1` });
        return { status: 0, body: '' };
      },
      refusal(409, 'hotel.already-added'),
    );
    await h.application('/hotels/new');
    h.type('Chestnuts');
    await h.press('Add hotel');
    expect(h.shows('Could not save the name')).toBe(true);

    h.type('Maples');
    await h.press('Add hotel');

    expect(h.state.writes).toHaveLength(2);
    expect(h.operationIds()[1]).not.toBe(h.operationIds()[0]);
    const id = h.state.writes[0]!.body.hotelId;
    expect(h.at()).toBe(`/hotels/${id}`);
    expect(h.field().value).toBe('Maples');
    expect(h.disabled('Save name')).toBe(false);
    expect(h.shows('This hotel was already added')).toBe(true);
    expect(h.shows('Present value: Chestnuts')).toBe(true);

    // Renaming to a third name and returning via browser Back must not restore the stale draft.
    h.type('Oaks');
    await h.press('Save name');
    expect(h.state.writes[2]).toEqual({
      path: '/room-management/hotels/rename',
      body: {
        operationId: expect.any(String),
        version: `v-${id}-1`,
        hotelId: id,
        name: 'Oaks',
      },
    });

    fireEvent.click(screen.getByRole('button', { name: 'Hotel A' }), { detail: 1, clientY: 999 });
    await settle();
    expect(h.at()).toBe(`/hotels/${A}`);

    window.history.back();
    await settle();
    expect(h.at()).toBe(`/hotels/${id}`);
    expect(h.field().value).toBe('Oaks');
  });

  it('keeps the added-already comparison with an empty name and after a failed save until saved', async () => {
    h.state.answers.push(
      ({ hotelId }) => {
        h.state.names.set(hotelId, { name: 'Chestnuts', version: `v-${hotelId}-1` });
        return { status: 0, body: '' };
      },
      refusal(409, 'hotel.already-added'),
    );
    await h.application('/hotels/new');
    h.type('Chestnuts');
    await h.press('Add hotel');
    h.type('Maples');
    await h.press('Add hotel');

    h.type('');
    await h.press('Save name');
    expect(h.shows('Enter the name of the hotel.')).toBe(true);
    expect(h.shows('This hotel was already added')).toBe(true);
    expect(h.shows('Present value: Chestnuts')).toBe(true);
    expect(h.state.writes).toHaveLength(2);

    h.type('Maples');
    h.state.answers.push(refusal(500));
    await h.press('Save name');
    expect(h.shows('Could not save the name')).toBe(true);
    expect(h.shows('Present value: Chestnuts')).toBe(true);

    await h.press('Save name');
    expect(h.shows('Present value: Chestnuts')).toBe(false);
    expect(h.panel().queryByRole('button', { name: 'Use present values' })).toBeNull();
  });

  it('gives a kept Add draft a new hotelId after Try again finds the first one done (Note 10ba6ad5)', async () => {
    h.state.answers.push(({ hotelId }) => {
      h.state.names.set(hotelId, { name: 'First', version: `v-${hotelId}-1` });
      return { status: 0, body: '' };
    });
    await h.application('/hotels/new');
    h.type('First');
    await h.press('Add hotel');

    // User types a second hotel name and reloads.
    h.type('Second');
    await h.reload();

    expect(h.shows('We do not know whether “Add hotel” was done')).toBe(true);
    expect(h.field().value).toBe('Second');
    expect(h.state.writes).toHaveLength(1);

    // Replay finds the first one done (equal response, no replayed flag).
    const firstId = h.state.writes[0]!.body.hotelId;
    h.state.answers.push({ body: { version: `v-${firstId}-1` } });
    await h.press('Try again');

    expect(h.state.writes).toHaveLength(2);
    expect(h.operationIds()[1]).toBe(h.operationIds()[0]);
    expect(h.shows('Hotel added: First')).toBe(true);
    expect(h.field().value).toBe('Second');

    // Now adding the second hotel uses a brand-new hotelId and operationId.
    await h.press('Add hotel');

    expect(h.state.writes).toHaveLength(3);
    expect(h.state.writes[2]!.body.hotelId).not.toBe(firstId);
    expect(h.state.writes[2]!.body.name).toBe('Second');
    expect(h.operationIds()[2]).not.toBe(h.operationIds()[0]);
  });

  it('restores draft over reload and expired sign-in, never writes automatically, and erases on leave (N9)', async () => {
    h.state.answers.push(refusal(401));
    await h.application('/hotels/new');
    h.type('Draft Hotel');
    await h.press('Add hotel');

    expect(signIn).toHaveBeenCalledTimes(1);
    expect(h.state.writes).toHaveLength(1);

    // Reload after sign-in: draft and unfinished operation are restored, nothing sent automatically.
    await h.reload();
    expect(h.state.writes).toHaveLength(1);
    expect(h.field().value).toBe('Draft Hotel');
    expect(h.shows('We do not know whether “Add hotel” was done')).toBe(true);

    // Leaving erases the draft from sessionStorage.
    fireEvent.click(screen.getByRole('button', { name: 'Hotel A' }), { detail: 1, clientY: 999 });
    await settle();
    expect(Object.values({ ...sessionStorage }).join('')).not.toContain('Draft Hotel');
  });

  it('waits when hotel rights are unknown, keeping the typed name readable and sending nothing until rights are known (N8)', async () => {
    h.state.answers.push({ status: 0, body: '' });
    await h.application('/hotels/new');
    h.type('Draft Hotel');
    await h.press('Add hotel');
    expect(h.state.writes).toHaveLength(1);

    // Reload when room-management/my-rights fails (500) while other modules name a hotel so the shell stays open.
    h.state.rightsFails = true;
    h.state.forAll = false;
    await h.reload();

    expect(h.shows('You no longer have access to this')).toBe(false);
    expect(h.shows('We do not know whether “Add hotel” was done')).toBe(false);
    expect(h.field().value).toBe('Draft Hotel');
    expect(h.disabled('Add hotel')).toBe(true);
    expect(Object.values({ ...sessionStorage }).join('')).toContain('hotel.add');

    // Pressing Try again only retries reading rights (0 new writes).
    await h.press('Try again');
    expect(h.state.writes).toHaveLength(1);

    // Once rights succeed on retry, Try again of the unfinished operation appears and replays.
    h.state.rightsFails = false;
    h.state.forAll = true;
    await h.press('Try again');
    expect(h.shows('We do not know whether “Add hotel” was done')).toBe(true);
    expect(h.field().value).toBe('Draft Hotel');

    await h.press('Try again');
    expect(h.state.writes).toHaveLength(2);
    expect(h.operationIds()[1]).toBe(h.operationIds()[0]);
  });

  it('keeps the draft readable when the right to add hotels is lost (N8)', async () => {
    await h.application('/hotels/new');
    h.type('Lost Right Hotel');
    h.state.forAll = false;
    await h.reload();

    expect(h.shows('You no longer have access to this')).toBe(true);
    expect(h.shows('Lost Right Hotel')).toBe(true);
    expect(h.panel().queryByRole('button', { name: 'Add hotel' })).toBeNull();
  });

  it('does not move the user who went elsewhere on late done (K4)', async () => {
    const answer = h.later();
    await h.application('/hotels/new');
    h.type('Chestnuts');
    await h.press('Add hotel');
    fireEvent.click(screen.getByRole('button', { name: 'Hotel A' }), { detail: 1, clientY: 999 });
    await settle();

    await answer({ body: { version: 'v-late' } });

    expect(h.at()).toBe(`/hotels/${A}`);
  });

  it('does not hijack a second New hotel panel when an earlier add answers late', async () => {
    const answer = h.later();
    await h.application('/hotels/new');
    h.type('First');
    await h.press('Add hotel');

    fireEvent.click(screen.getByRole('button', { name: 'Hotel A' }), { detail: 1, clientY: 999 });
    await settle();
    fireEvent.click(screen.getByRole('button', { name: 'Add hotel' }), { detail: 1, clientY: 1100 });
    await settle();
    h.type('Second');

    await answer({ body: { version: 'v-late' } });

    expect(h.at()).toBe('/hotels/new');
    expect(h.field().value).toBe('Second');
  });

  it('tells a failed adding above the list with the typed name when left', async () => {
    const { router } = await h.application('/hotels/new');
    const answer = h.later();
    h.type('Under the Limes');
    await h.press('Add hotel');
    await act(() => router.navigate({ to: '/hotels' }));

    await answer({ status: 500, body: {} });

    expect(toldFailures()).toEqual(['Could not save the nameUnder the Limes']);
  });

  it('done-but-unread Try again opens the new hotel after resize', async () => {
    const layout = resizableWindow();
    h.state.answers.push(({ hotelId, name }) => {
      h.state.names.set(hotelId, { name: name!, version: `v-${hotelId}-1` });
      h.state.listFails = true;
      return { body: { version: `v-${hotelId}-1` } };
    });
    await h.application('/hotels/new');
    h.type('Chestnuts');
    await h.press('Add hotel');
    expect(h.at()).toBe('/hotels/new');

    const release = h.holdList();
    h.state.listFails = false;
    await h.press('Try again');
    await layout.becomePhone();
    await release();

    expect(h.at()).toBe(`/hotels/${h.state.writes[0]!.body.hotelId}`);
    expect(h.state.writes).toHaveLength(1);
  });

  it('done-but-unread Try again opens nothing when the panel was left, and still reads the list', async () => {
    h.state.answers.push(({ hotelId, name }) => {
      h.state.names.set(hotelId, { name: name!, version: `v-${hotelId}-1` });
      h.state.listFails = true;
      return { body: { version: `v-${hotelId}-1` } };
    });
    const { router } = await h.application('/hotels/new');
    h.type('Chestnuts');
    await h.press('Add hotel');
    const release = h.holdList();
    h.state.listFails = false;
    await h.press('Try again');
    await act(() => router.navigate({ to: '/hotels' }));
    await settle();

    await release();

    expect(h.at()).toBe('/hotels');
    expect(screen.queryByRole('button', { name: /Chestnuts/ })).not.toBeNull();
  });

  it('done-but-unread Try again leaves alone a panel that was left and opened again', async () => {
    h.state.answers.push(({ hotelId, name }) => {
      h.state.names.set(hotelId, { name: name!, version: `v-${hotelId}-1` });
      h.state.listFails = true;
      return { body: { version: `v-${hotelId}-1` } };
    });
    const { router } = await h.application('/hotels/new');
    h.type('Chestnuts');
    await h.press('Add hotel');
    const release = h.holdList();
    h.state.listFails = false;
    await h.press('Try again');
    await act(() => router.navigate({ to: '/hotels' }));
    await settle();
    await act(() => router.navigate({ to: '/hotels/new' }));
    await settle();
    h.type('Second');

    await release();

    expect(h.at()).toBe('/hotels/new');
    expect(h.field().value).toBe('Second');
  });

  it('done-but-unread Try again opens nothing when overtaken by another Add hotel', async () => {
    h.state.answers.push(({ hotelId, name }) => {
      h.state.names.set(hotelId, { name: name!, version: `v-${hotelId}-1` });
      h.state.listFails = true;
      return { body: { version: `v-${hotelId}-1` } };
    }, 'never');
    await h.application('/hotels/new');
    h.type('Chestnuts');
    await h.press('Add hotel');
    const release = h.holdList();
    h.state.listFails = false;
    await h.press('Try again');
    await h.press('Add hotel');
    await release();

    expect(h.state.writes).toHaveLength(2);
    expect(h.at()).toBe('/hotels/new');
  });
});
