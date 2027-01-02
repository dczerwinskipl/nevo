// @vitest-environment jsdom
/** Naming and renaming a hotel: full-application tests covering versioned writes, conflict, replay, N4, N8, N9, F1, F3, leave, resize, reload. */
import { act, cleanup, fireEvent, screen } from '@testing-library/react';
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

describe('naming and renaming a hotel', () => {
  it('adds a hotel without a name, with its hotelId and operationId, and updates the list', async () => {
    await h.application(`/hotels/${C}`);
    h.type('  Under the Limes ');
    await h.press('Save name');

    expect(h.state.writes).toEqual([
      { path: '/room-management/hotels', body: { operationId: expect.any(String), hotelId: C, name: 'Under the Limes' } },
    ]);
    expect(screen.getByRole('button', { name: 'Under the Limes' })).toBeTruthy();
    expect(h.field().value).toBe('Under the Limes');
    expect(h.shows('Name saved: Under the Limes')).toBe(true);
  });

  it('renames a hotel with hotelId, version and operationId only after a change', async () => {
    await h.application(`/hotels/${A}`);
    expect(h.disabled('Save name')).toBe(true);

    h.type('Baltic');
    await h.press('Save name');

    expect(h.state.writes).toEqual([
      {
        path: '/room-management/hotels/rename',
        body: { operationId: expect.any(String), hotelId: A, version: `v-${A}-1`, name: 'Baltic' },
      },
    ]);
    expect(screen.getByRole('combobox').textContent).toContain('Baltic');
  });

  it.each([
    ['', 'Enter the name of the hotel.'],
    ['x'.repeat(101), 'The name can have at most 100 characters.'],
  ])('sends nothing for invalid name "%s"', async (name, error) => {
    await h.application(`/hotels/${C}`);
    h.type(name);
    await h.press('Save name');

    expect(h.shows(error)).toBe(true);
    expect(h.state.writes).toEqual([]);
  });

  it.each([
    ['hotel.invalid-name', refusal(409, 'hotel.invalid-name'), 'Enter the name of the hotel.', false],
    ['hotel.name-too-long', refusal(409, 'hotel.name-too-long'), 'The name can have at most 100 characters.', false],
    ['concurrency-conflict', refusal(409, 'concurrency-conflict'), 'Somebody changed this hotel', false],
    ['403', refusal(403), 'You no longer have access to this', false],
    ['500', refusal(500), 'Could not save the name', true],
    ['a service that is down', { status: 502, body: '<html>' }, 'Could not save the name', true],
    ['a lost answer', { status: 0, body: '' }, 'Could not save the name', true],
  ])('keeps what was typed after %s and reuses operationId only on unknown', async (_, reply, message, sameOp) => {
    h.state.answers.push(reply);
    await h.application(`/hotels/${A}`);
    h.type('Baltic');
    await h.press('Save name');

    expect(h.shows(message)).toBe(true);
    expect(h.field().value).toBe('Baltic');
    expect(h.disabled('Save name')).toBe(false);

    await h.press('Save name');
    expect(h.shows(message)).toBe(false);
    expect(h.state.writes).toHaveLength(2);
    if (sameOp) {
      expect(h.operationIds()[1]).toBe(h.operationIds()[0]);
    } else {
      expect(h.operationIds()[1]).not.toBe(h.operationIds()[0]);
    }
  });

  it('shows the present name beside the typed one on conflict until Use present values is pressed, and keeps comparison after a failed save', async () => {
    h.state.answers.push(
      () => {
        h.state.names.set(A, { name: 'Theirs', version: `v-${A}-2` });
        return refusal(409, 'concurrency-conflict');
      },
      refusal(500),
    );
    await h.application(`/hotels/${A}`);
    h.type('Baltic');
    await h.press('Save name');

    expect(h.shows('Present value: Theirs')).toBe(true);
    expect(h.field().value).toBe('Baltic');

    // A later failed save keeps the comparison open.
    await h.press('Save name');
    expect(h.shows('Could not save the name')).toBe(true);
    expect(h.shows('Present value: Theirs')).toBe(true);
    expect(h.state.writes[1]!.body.version).toBe(`v-${A}-2`);

    await h.press('Use present values');
    expect(h.field().value).toBe('Theirs');
    expect(h.shows('Somebody changed this hotel')).toBe(false);
    expect(h.shows('Could not save the name')).toBe(false);
    expect(document.activeElement).toBe(h.field());
  });

  it('is only a failed save when the present name cannot be read after conflict', async () => {
    h.state.answers.push(() => {
      h.state.listFails = true;
      return refusal(409, 'concurrency-conflict');
    });
    await h.application(`/hotels/${A}`);
    h.type('Baltic');
    await h.press('Save name');

    expect(h.shows('Could not save the name')).toBe(true);
    expect(h.shows('Somebody changed this hotel')).toBe(false);
  });

  it('keeps what was typed readable after 404 or deletion during conflict, and never adds it again', async () => {
    h.state.answers.push(() => {
      h.state.names.delete(A);
      return refusal(409, 'concurrency-conflict');
    });
    await h.application(`/hotels/${A}`);
    h.type('Baltic');
    await h.press('Save name');

    expect(h.shows('This hotel is no longer in the list')).toBe(true);
    expect(h.shows('It cannot be saved. What you typed is still here.')).toBe(true);
    expect(h.field().value).toBe('Baltic');
    expect(h.disabled('Save name')).toBe(true);
    expect(h.panel().queryByRole('button', { name: 'Delete hotel' })).toBeNull();
    fireEvent.submit(h.field().closest('form')!);
    await settle();
    expect(h.state.writes).toHaveLength(1);
  });

  it.each([
    ['Mine', false],
    ['Theirs', true],
  ])('after hotel.already-added on unnamed hotel counts it as named when present is "%s"', async (theirs, told) => {
    h.state.answers.push(() => {
      h.state.names.set(C, { name: theirs, version: `v-${C}-1` });
      return refusal(409, 'hotel.already-added');
    });
    await h.application(`/hotels/${C}`);
    h.type('Mine');
    await h.press('Save name');

    expect(h.shows('This hotel already has a name')).toBe(told);
    expect(h.shows('Name saved: Mine')).toBe(!told);
    expect(h.field().value).toBe('Mine');
  });

  it('distinguishes replay done vs changed-since from returned version and fresh state, not guessed state (N4)', async () => {
    h.state.answers.push({ status: 0, body: '' });
    await h.application(`/hotels/${A}`);
    h.type('Baltic');
    await h.press('Save name');

    // Misleading present state on reload: even if present name is already 'Baltic', reload does not guess!
    h.state.names.set(A, { name: 'Baltic', version: `v-${A}-3` });
    await h.reload();
    expect(h.state.writes).toHaveLength(1);
    expect(h.shows('We do not know whether “Save name” was done')).toBe(true);

    // Replay returns the version our operation wrote (v-2), while fresh list has v-3 -> changed since!
    h.state.answers.push({ body: { version: `v-${A}-2` } });
    await h.press('Try again');

    expect(h.state.writes).toHaveLength(2);
    expect(h.operationIds()[1]).toBe(h.operationIds()[0]);
    expect(h.state.writes[1]!.body.version).toBe(`v-${A}-1`);
    expect(h.shows('This was done. It has been changed since.')).toBe(true);
    expect(h.shows('Name saved: Baltic')).toBe(false);
  });

  it('replays done without intervening change as usual notification, and keeps a newer typed name without claiming a conflict (F1)', async () => {
    h.state.answers.push({ status: 0, body: '' });
    await h.application(`/hotels/${A}`);
    h.type('Baltic');
    await h.press('Save name');

    // User types another name before reload; the first save actually succeeded with v-2.
    h.type('Adriatic');
    h.state.names.set(A, { name: 'Baltic', version: `v-${A}-2` });
    await h.reload();

    h.state.answers.push({ body: { version: `v-${A}-2` } });
    await h.press('Try again');

    expect(h.shows('Name saved: Baltic')).toBe(true);
    expect(h.field().value).toBe('Adriatic');
    expect(h.shows('Somebody changed this hotel')).toBe(false);
    expect(h.shows('Present value: Baltic')).toBe(false);
  });

  it('settles the draft cleanly without claiming a conflict when the layout resizes during a done save (F1)', async () => {
    const layout = resizableWindow();
    const answer = h.later();
    await h.application(`/hotels/${A}`);
    h.type('Baltic');
    await h.press('Save name');

    await layout.becomePhone();
    h.state.names.set(A, { name: 'Baltic', version: `v-${A}-2` });
    await answer({ body: { version: `v-${A}-2` } });

    expect(h.shows('Name saved: Baltic')).toBe(true);
    expect(h.field().value).toBe('Baltic');
    expect(h.disabled('Save name')).toBe(true);
    expect(h.shows('Somebody changed this hotel')).toBe(false);
  });

  it('handles expired sign-in, restores draft over reload with comparison if changed while away, and erases on leave (N9)', async () => {
    h.state.answers.push(refusal(401));
    await h.application(`/hotels/${A}`);
    h.type('Baltic');
    await h.press('Save name');

    expect(signIn).toHaveBeenCalledTimes(1);
    h.state.names.set(A, { name: 'Colleague', version: `v-${A}-9` });
    await h.reload();

    expect(h.state.writes).toHaveLength(1);
    expect(h.field().value).toBe('Baltic');
    expect(h.shows('Present value: Colleague')).toBe(true);
    expect(h.shows('Somebody changed this hotel')).toBe(true);

    // Leaving erases the draft from sessionStorage.
    fireEvent.click(screen.getByRole('button', { name: 'Hotel B' }), { detail: 1, clientY: 999 });
    await settle();
    expect(Object.values({ ...sessionStorage }).join('')).not.toContain('Baltic');
  });

  it('waits when hotel rights are unknown instead of claiming gone or offering Try again (F3)', async () => {
    h.state.answers.push({ status: 0, body: '' });
    await h.application(`/hotels/${A}`);
    h.type('Baltic');
    await h.press('Save name');

    h.state.rightsFails = true;
    await h.reload();

    expect(h.shows('This hotel is no longer in the list')).toBe(false);
    expect(h.shows('We do not know whether “Save name” was done')).toBe(false);
    expect(Object.values({ ...sessionStorage }).join('')).toContain('hotel.rename');

    // Once rights succeed on retry, the draft and unfinished operation are restored.
    h.state.rightsFails = false;
    await h.press('Try again');
    expect(h.shows('We do not know whether “Save name” was done')).toBe(true);
    expect(h.field().value).toBe('Baltic');
  });

  it('keeps draft readable when right to hotel is lost (N8)', async () => {
    await h.application(`/hotels/${A}`);
    h.type('My Secret Draft');
    h.state.manageable = [B];
    await h.reload();

    expect(h.shows('You no longer have access to this')).toBe(true);
    expect(h.shows('My Secret Draft')).toBe(true);
    expect(h.panel().queryByRole('button', { name: 'Save name' })).toBeNull();
  });

  it('survives resize while a save is in flight and shows failure on the rebuilt panel', async () => {
    const layout = resizableWindow();
    const answer = h.later();
    await h.application(`/hotels/${A}`);
    h.type('Baltic');
    await h.press('Save name');

    await layout.becomePhone();
    await answer(refusal(500) as { status?: number; body: unknown });

    expect(h.shows('Could not save the name')).toBe(true);
  });

  it('tells a failed save above the list when left', async () => {
    const { router } = await h.application(`/hotels/${A}`);
    const answer = h.later();
    h.type('Baltic');
    await h.press('Save name');
    await act(() => router.navigate({ to: '/hotels/$hotelId', params: { hotelId: B } }));
    await settle();

    await answer(refusal(500) as { status?: number; body: unknown });

    expect(toldFailures()).toEqual(['Could not save the nameHotel A']);
    expect(h.field().value).toBe('Hotel B');
  });

  it.each([
    ['fails', true],
    ['succeeds', false],
  ])('leaves a newer failure message when an overtaken done-but-unread reading %s', async (_, fails) => {
    h.state.answers.push(
      () => {
        h.state.listFails = true;
        return { body: { version: `v-${A}-2` } };
      },
      refusal(500),
    );
    await h.application(`/hotels/${A}`);
    h.type('Baltic');
    await h.press('Save name');
    const release = h.holdList();
    await h.press('Try again');
    h.type('Adriatic');
    await h.press('Save name');
    expect(h.shows('Could not save the name')).toBe(true);

    h.state.listFails = fails;
    await release();

    expect(h.shows('Could not save the name')).toBe(true);
    expect(h.shows('Done, but the present state could not be read')).toBe(false);
  });

  it('sends only once while a save is in flight and handles done-but-unread', async () => {
    const answer = h.later();
    await h.application(`/hotels/${A}`);
    h.type('Baltic');
    await h.press('Save name');

    fireEvent.submit(h.field().closest('form')!);
    await h.press('Saving');
    h.state.listFails = true;
    await answer({ body: { version: `v-${A}-2` } });

    expect(h.state.writes).toHaveLength(1);
    expect(h.shows('Done, but the present state could not be read')).toBe(true);

    h.state.listFails = false;
    await h.press('Try again');
    expect(h.shows('Done, but the present state could not be read')).toBe(false);
    expect(h.state.writes).toHaveLength(1);
  });
});
