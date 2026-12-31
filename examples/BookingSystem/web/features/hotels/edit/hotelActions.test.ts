// @vitest-environment jsdom
/** The actions on a hotel, on the pages of the application, with a network that answers as the services do. */
import { act, cleanup, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, vi } from 'vitest';

import { createBookingRouter } from '../../../app/router';
import { A, B, it, open, replyWith, resizableWindow, settle, toldFailures, wideWindow, type Reply } from '../../../test-support/application';

vi.mock('../../../shared/session', () => ({
  currentToken: () => 'token',
  currentUserName: () => 'maria',
  signIn: vi.fn(),
  signOut: vi.fn(),
  signOutEverywhere: vi.fn(),
}));

const C = '00000000-0000-0000-0000-00000000000c';

/** What the services know: hotel C has no name and no rooms, B has none either, A has two. */
let names: Map<string, string>;
let rooms: Record<string, number>;
let forAll: boolean;
/** The hotels whose rooms the user may read. */
let readable: string[];
let listFails: boolean;
let writes: { path: string; body: { hotelId: string; name?: string } }[];
/** The list is answered once this resolves. */
let listGate: Promise<void> | undefined;
/** What the next writes are answered with; nothing more: done. */
let answers: (Reply | ((body: { hotelId: string; name?: string }) => Reply))[];

const refusal = (status: number, nevoCode?: string): Reply => ({ status, body: { nevoOutcome: 'failed', nevoCode } });
const items = (list: unknown[]) => ({ body: { items: list, total: list.length } });

function server() {
  replyWith((url, { method, body }) => {
    const path = url.pathname.replace('/api', '');
    if (path.endsWith('/my-rights')) {
      const permissions = {
        'room-management': ['hotels.manage', 'rooms.manage', 'rooms.read'],
        availability: ['availability.read'],
        reservations: ['reservations.read', 'reservations.manage'],
      }[path.split('/')[1] as 'room-management' | 'availability' | 'reservations'];

      return {
        body: {
          rights: permissions.map((permission) => ({
            permission,
            allHotels: forAll,
            hotels: forAll ? [] : permission === 'rooms.read' ? readable : [A, B, C],
          })),
        },
      };
    }
    if (method === 'POST') {
      const sent = body as { hotelId: string; name?: string };
      writes.push({ path, body: sent });
      const answer = answers.shift();
      if (answer) {
        return typeof answer === 'function' ? answer(sent) : answer;
      }
      if (path === '/room-management/hotels/delete') {
        names.delete(sent.hotelId);
      } else {
        names.set(sent.hotelId, sent.name!);
      }
      return { body: {} };
    }
    if (path === '/room-management/hotels') {
      const respond = () =>
        (listFails
          ? refusal(500)
          : items([...names].map(([hotelId, name]) => ({ hotelId, name, version: `v-${hotelId}` })))) as {
          status?: number;
          body: unknown;
        };
      return listGate ? listGate.then(respond) : respond();
    }
    if (path === '/room-management/rooms') {
      const hotelId = url.searchParams.get('hotelId')!;
      return items(Array.from({ length: rooms[hotelId] ?? 0 }, (_, index) => ({ roomId: `${index}`, hotelId, name: `${index}` })));
    }

    return undefined;
  });
}

beforeEach(() => {
  localStorage.clear();
  wideWindow();
  names = new Map([
    [A, 'Hotel A'],
    [B, 'Hotel B'],
  ]);
  rooms = { [A]: 2 };
  forAll = false;
  readable = [A, B, C];
  listFails = false;
  listGate = undefined;
  writes = [];
  answers = [];
  server();
});
afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const application = (address: string) => open(address, createBookingRouter);
const panel = () => within(document.querySelector<HTMLElement>('[data-workspace-surface="secondary"]:not([inert])')!);
const field = () => panel().getByLabelText<HTMLInputElement>('Name of the hotel');
const type = (name: string) => fireEvent.change(field(), { target: { value: name } });
// Each click somewhere else than the one before: not the second click of a double click.
let height = 0;
const press = async (name: string) => {
  fireEvent.click(panel().getByRole('button', { name }), { detail: 1, clientY: (height += 100) });
  await settle();
};
const remove = async () => {
  await press('Delete hotel');
  await press('Delete hotel');
};
const shows = (text: string) => screen.queryAllByText(text).length > 0;
const disabled = (name: string) => panel().getByRole<HTMLButtonElement>('button', { name }).disabled;
const at = () => window.location.pathname;
const sent = () => writes.map(({ path, body }) => [path, body.name]);
/** An answer that comes when the test says so. */
function later() {
  let answer!: (reply: { status?: number; body: unknown }) => void;
  answers.push(new Promise((done) => (answer = done)));

  return async (reply: { status?: number; body: unknown }) => {
    answer(reply);
    await settle();
  };
}

describe('saving a name', () => {
  it('adds a hotel without one, with its id, and the name is at once in the list', async () => {
    await application(`/hotels/${C}`);
    type('  Under the Limes ');
    await press('Save name');

    expect(writes).toEqual([
      { path: '/room-management/hotels', body: { operationId: expect.any(String), hotelId: C, name: 'Under the Limes' } },
    ]);
    expect(screen.getByRole('button', { name: 'Under the Limes' })).toBeTruthy();
    expect(field().value).toBe('Under the Limes');
    expect(shows('Name saved: Under the Limes')).toBe(true);
  });

  it('renames a hotel that has one, only after a change, and the name is on top at once', async () => {
    await application(`/hotels/${A}`);
    expect(disabled('Save name')).toBe(true);

    type('Baltic');
    await press('Save name');

    expect(sent()).toEqual([['/room-management/hotels/rename', 'Baltic']]);
    expect(screen.getByRole('combobox').textContent).toContain('Baltic');
  });

  it.each([
    ['', 'Enter the name of the hotel.'],
    ['x'.repeat(101), 'The name can have at most 100 characters.'],
  ])('sends nothing for the name "%s"', async (name, error) => {
    await application(`/hotels/${C}`);
    type(name);
    await press('Save name');

    expect(shows(error)).toBe(true);
    expect(writes).toEqual([]);
  });

  it.each([
    ['hotel.invalid-name', refusal(409, 'hotel.invalid-name'), 'Enter the name of the hotel.'],
    ['hotel.name-too-long', refusal(409, 'hotel.name-too-long'), 'The name can have at most 100 characters.'],
    ['a change at the same moment', refusal(409, 'concurrency-conflict'), 'Somebody changed this hotel'],
    ['403', refusal(403), 'You no longer have access to this'],
    ['500', refusal(500), 'Could not save the name'],
    ['a service that is down', { status: 502, body: '<html>' }, 'Could not save the name'],
    ['a lost answer', { status: 0, body: '' }, 'Could not save the name'],
  ])('keeps what was typed and says why after %s', async (_, reply, message) => {
    answers.push(reply);
    await application(`/hotels/${A}`);
    type('Baltic');
    await press('Save name');

    expect(shows(message)).toBe(true);
    expect(field().value).toBe('Baltic');
    expect(disabled('Save name')).toBe(false);

    await press('Save name');
    expect(shows(message)).toBe(false);
    expect(sent()).toHaveLength(2);
  });

  it('keeps what was typed readable after 404, and cannot save it', async () => {
    answers.push(refusal(404));
    await application(`/hotels/${A}`);
    type('Baltic');
    await press('Save name');

    expect(shows('This hotel is no longer in the list')).toBe(true);
    expect(shows('It cannot be saved. What you typed is still here.')).toBe(true);
    expect(field().value).toBe('Baltic');
    expect(disabled('Save name')).toBe(true);
    expect(panel().queryByRole('button', { name: 'Delete hotel' })).toBeNull();
  });

  it('keeps what was typed when the hotel has left the list', async () => {
    forAll = true;
    answers.push(() => {
      names.delete(A);
      return refusal(409, 'concurrency-conflict');
    });
    await application(`/hotels/${A}`);
    type('Baltic');
    await press('Save name');

    expect(shows('This hotel is no longer in the list')).toBe(true);
    expect(field().value).toBe('Baltic');
    expect(disabled('Save name')).toBe(true);
  });

  it('shows the present name beside the typed one after somebody else, until that one is taken', async () => {
    answers.push(() => {
      names.set(A, 'Theirs');
      return refusal(409, 'concurrency-conflict');
    });
    await application(`/hotels/${A}`);
    type('Baltic');
    await press('Save name');

    expect(shows('Present value: Theirs')).toBe(true);
    expect(field().value).toBe('Baltic');

    await press('Use present values');

    expect(field().value).toBe('Theirs');
    expect(shows('Somebody changed this hotel')).toBe(false);
    expect(sent()).toHaveLength(1);
  });

  it('is only a failed save when the present name could not be read', async () => {
    answers.push(() => {
      listFails = true;
      return refusal(409, 'concurrency-conflict');
    });
    await application(`/hotels/${A}`);
    type('Baltic');
    await press('Save name');

    expect(shows('Could not save the name')).toBe(true);
    expect(shows('Somebody changed this hotel')).toBe(false);
  });

  it('reads the list again when somebody else has changed the hotel at the same moment', async () => {
    answers.push(() => {
      names.set(A, 'Theirs');
      return refusal(409, 'concurrency-conflict');
    });
    await application(`/hotels/${A}`);
    type('Mine');
    await press('Save name');

    expect(screen.getByRole('button', { name: 'Theirs' })).toBeTruthy();
    expect(field().value).toBe('Mine');
  });

  it.each([
    ['Mine', false],
    ['Theirs', true],
  ])('after "already added" counts the hotel as named when it is "%s"', async (theirs, told) => {
    answers.push(() => {
      names.set(C, theirs);
      return refusal(409, 'hotel.already-added');
    });
    await application(`/hotels/${C}`);
    type('Mine');
    await press('Save name');

    expect(shows('This hotel already has a name')).toBe(told);
    expect(shows('Name saved: Mine')).toBe(!told);
    expect(screen.getByRole('button', { name: theirs })).toBeTruthy();
    expect(field().value).toBe('Mine');
  });

  it('says that it is done when only the reading afterwards fails, and then only reads', async () => {
    answers.push(() => {
      names.set(A, 'Baltic');
      listFails = true;
      return { body: {} };
    });
    await application(`/hotels/${A}`);
    type('Baltic');
    await press('Save name');

    expect(shows('Done, but the present state could not be read')).toBe(true);
    listFails = false;
    fireEvent.click(panel().getByRole('button', { name: 'Try again' }), { detail: 1, clientY: (height += 100) });
    await settle();

    expect(shows('Done, but the present state could not be read')).toBe(false);
    expect(writes).toHaveLength(1);
  });

  it('is sent once while its answer is on the way', async () => {
    const answer = later();
    await application(`/hotels/${A}`);
    type('Baltic');
    await press('Save name');

    fireEvent.submit(field().closest('form')!);
    await press('Saving');
    await answer({ body: {} });

    expect(writes).toHaveLength(1);
  });
});

describe('adding a hotel', () => {
  beforeEach(() => {
    forAll = true;
  });

  it('adds it and opens its panel', async () => {
    await application('/hotels/new');
    type('Chestnuts');
    await press('Add hotel');

    const { hotelId } = writes[0]!.body;
    expect(at()).toBe(`/hotels/${hotelId}`);
    expect(field().value).toBe('Chestnuts');
    expect(shows('Hotel added: Chestnuts')).toBe(true);
  });

  it.each([
    ['403', refusal(403), 'You no longer have access to this'],
    ['500', refusal(500), 'Could not save the name'],
    ['a lost answer', { status: 0, body: '' }, 'Could not save the name'],
    ['hotel.name-too-long', refusal(409, 'hotel.name-too-long'), 'The name can have at most 100 characters.'],
  ])('repeats with the same id after %s', async (_, reply, message) => {
    answers.push(reply);
    await application('/hotels/new');
    type('Chestnuts');
    await press('Add hotel');
    expect(shows(message)).toBe(true);
    expect(field().value).toBe('Chestnuts');

    await press('Add hotel');

    expect(writes[1]!.body.hotelId).toBe(writes[0]!.body.hotelId);
    expect(at()).toBe(`/hotels/${writes[0]!.body.hotelId}`);
  });

  it('counts "already added" with the same name as done', async () => {
    answers.push(({ hotelId, name }) => {
      names.set(hotelId, name!);
      return refusal(409, 'hotel.already-added');
    });
    await application('/hotels/new');
    type('Chestnuts');
    await press('Add hotel');

    expect(at()).toBe(`/hotels/${writes[0]!.body.hotelId}`);
  });

  it('opens the added hotel with the typed name when a lost answer is retried with another name', async () => {
    answers.push(
      ({ hotelId }) => {
        names.set(hotelId, 'Chestnuts');
        return { status: 0, body: '' };
      },
      refusal(409, 'hotel.already-added'),
    );
    await application('/hotels/new');
    type('Chestnuts');
    await press('Add hotel');
    expect(shows('Could not save the name')).toBe(true);

    type('Maples');
    await press('Add hotel');

    expect(at()).toBe(`/hotels/${writes[0]!.body.hotelId}`);
    expect(field().value).toBe('Maples');
    expect(disabled('Save name')).toBe(false);
    expect(shows('This hotel was already added')).toBe(true);
    expect(shows('Present value: Chestnuts')).toBe(true);

    // Renaming to a third name and returning via browser Back must not restore the stale draftName.
    type('Oaks');
    await press('Save name');
    expect(writes[2]).toEqual({
      path: '/room-management/hotels/rename',
      body: {
        operationId: expect.any(String),
        version: `v-${writes[0]!.body.hotelId}`,
        hotelId: writes[0]!.body.hotelId,
        name: 'Oaks',
      },
    });

    fireEvent.click(screen.getByRole('button', { name: 'Hotel A' }), { detail: 1, clientY: (height += 100) });
    await settle();
    expect(at()).toBe(`/hotels/${A}`);

    window.history.back();
    await settle();
    expect(at()).toBe(`/hotels/${writes[0]!.body.hotelId}`);
    expect(field().value).toBe('Oaks');
  });

  it('does not take the user back when they have gone somewhere else', async () => {
    const answer = later();
    await application('/hotels/new');
    type('Chestnuts');
    await press('Add hotel');
    fireEvent.click(screen.getByRole('button', { name: 'Hotel A' }), { detail: 1, clientY: (height += 100) });
    await settle();

    await answer({ body: {} });

    expect(at()).toBe(`/hotels/${A}`);
  });

  it('does not hijack a second "New hotel" panel when an earlier add answers late', async () => {
    const answer = later();
    await application('/hotels/new');
    type('First');
    await press('Add hotel');

    fireEvent.click(screen.getByRole('button', { name: 'Hotel A' }), { detail: 1, clientY: (height += 100) });
    await settle();
    fireEvent.click(screen.getByRole('button', { name: 'Add hotel' }), { detail: 1, clientY: (height += 100) });
    await settle();
    type('Second');

    await answer({ body: {} });

    expect(at()).toBe('/hotels/new');
    expect(field().value).toBe('Second');
  });

  it('after a failed reading opens the new hotel once the list is read, without adding again', async () => {
    answers.push(({ hotelId, name }) => {
      names.set(hotelId, name!);
      listFails = true;
      return { body: {} };
    });
    await application('/hotels/new');
    type('Chestnuts');
    await press('Add hotel');
    expect(at()).toBe('/hotels/new');

    listFails = false;
    fireEvent.click(panel().getByRole('button', { name: 'Try again' }), { detail: 1, clientY: (height += 100) });
    await settle();

    expect(at()).toBe(`/hotels/${writes[0]!.body.hotelId}`);
    expect(writes).toHaveLength(1);
  });
});

describe('"Try again" after "Add hotel"', () => {
  /** A hotel was added, the list could not be read, and it is now read again, answered when the test says so. */
  const unread = async () => {
    forAll = true;
    answers.push(({ hotelId, name }) => {
      names.set(hotelId, name!);
      listFails = true;
      return { body: {} };
    });
    const { router } = await application('/hotels/new');
    type('Chestnuts');
    await press('Add hotel');
    let release!: () => void;
    listGate = new Promise((done) => (release = done));
    listFails = false;
    await press('Try again');

    return {
      router,
      newHotel: `/hotels/${writes[0]!.body.hotelId}`,
      async release() {
        await act(async () => release());
        await settle();
      },
    };
  };
  const listed = () => screen.queryByRole('button', { name: /Chestnuts/ }) !== null;

  it('opens the new hotel when the panel was not left', async () => {
    const { newHotel, release } = await unread();

    await release();

    expect(at()).toBe(newHotel);
  });

  it('opens nothing when the panel was left, and still reads the list', async () => {
    const { router, release } = await unread();
    await act(() => router.navigate({ to: '/hotels' }));
    await settle();

    await release();

    expect(at()).toBe('/hotels');
    expect(listed()).toBe(true);
  });

  it('leaves alone a panel that was left and opened again', async () => {
    const { router, release } = await unread();
    await act(() => router.navigate({ to: '/hotels' }));
    await settle();
    await act(() => router.navigate({ to: '/hotels/new' }));
    await settle();
    type('Second');

    await release();

    expect(at()).toBe('/hotels/new');
    expect(field().value).toBe('Second');
  });

  it('opens the new hotel also when the layout changed meanwhile', async () => {
    const layout = resizableWindow();
    const { newHotel, release } = await unread();
    await layout.becomePhone();

    await release();

    expect(at()).toBe(newHotel);
  });
});

describe('"Try again" that another action has overtaken', () => {
  const UNREAD = 'Done, but the present state could not be read';
  const FAILED = 'Could not save the name';
  /** The list is answered when the returned function is called. */
  const holdList = () => {
    let release!: () => void;
    listGate = new Promise((done) => (release = done));

    return async () => {
      await act(async () => release());
      await settle();
    };
  };

  it.each([
    ['fails', true],
    ['succeeds', false],
  ])('leaves the newer message when the reading %s', async (_, fails) => {
    answers.push(
      () => {
        listFails = true;
        return { body: {} };
      },
      refusal(500),
    );
    await application(`/hotels/${A}`);
    type('Baltic');
    await press('Save name');
    const release = holdList();
    await press('Try again');
    type('Adriatic');
    await press('Save name');
    expect(shows(FAILED)).toBe(true);
    listFails = fails;

    await release();

    expect(shows(FAILED)).toBe(true);
    expect(shows(UNREAD)).toBe(false);
  });

  it('opens nothing while another "Add hotel" is on its way', async () => {
    forAll = true;
    answers.push(({ hotelId, name }) => {
      names.set(hotelId, name!);
      listFails = true;
      return { body: {} };
    }, 'never');
    await application('/hotels/new');
    type('Chestnuts');
    await press('Add hotel');
    const release = holdList();
    listFails = false;
    await press('Try again');
    await press('Add hotel');

    await release();

    expect(writes).toHaveLength(2);
    expect(at()).toBe('/hotels/new');
  });
});

describe('deleting a hotel', () => {
  it('takes the name from a hotel of a manager, which stays', async () => {
    await application(`/hotels/${B}`);
    await remove();

    expect(sent()).toEqual([['/room-management/hotels/delete', undefined]]);
    expect(at()).toBe(`/hotels/${B}`);
    expect(field().value).toBe('');
    expect(panel().queryByRole('button', { name: 'Delete hotel' })).toBeNull();
    expect(shows('Name of the hotel removed: Hotel B')).toBe(true);
  });

  it('takes it from the list with the right for all hotels, and closes its panel', async () => {
    forAll = true;
    await application(`/hotels/${B}`);
    await remove();

    expect(at()).toBe('/hotels');
    expect(screen.queryByRole('button', { name: 'Hotel B' })).toBeNull();
    expect(shows('Hotel deleted: Hotel B')).toBe(true);
  });

  it('leaves another panel open that the user has gone to before the answer', async () => {
    forAll = true;
    const answer = later();
    await application(`/hotels/${B}`);
    await remove();
    fireEvent.click(screen.getByRole('button', { name: 'Hotel A' }), { detail: 1, clientY: (height += 100) });
    await settle();

    await answer({ body: {} });

    expect(at()).toBe(`/hotels/${A}`);
  });

  it('cannot be used for a hotel with rooms, and says why', async () => {
    await application(`/hotels/${A}`);

    expect(disabled('Delete hotel')).toBe(true);
    expect(shows('A hotel with rooms cannot be deleted, also when they are out of use.')).toBe(true);
  });

  it('can be tried when the number of rooms is not known', async () => {
    readable = [B, C];
    await application(`/hotels/${A}`);

    expect(shows('Not known')).toBe(true);
    expect(disabled('Delete hotel')).toBe(false);
  });

  it('after "it has rooms" cannot be tried again, and the number is read again', async () => {
    answers.push(() => {
      rooms[B] = 1;
      return refusal(409, 'hotel.has-rooms');
    });
    await application(`/hotels/${B}`);
    await remove();

    expect(shows('This hotel cannot be deleted')).toBe(true);
    expect(disabled('Delete hotel')).toBe(true);
    expect(panel().queryByRole('button', { name: 'Keep hotel' })).toBeNull();
    expect(shows('1 room')).toBe(true);
  });

  it('shows the reason under "Delete hotel" after saving a new name following a has-rooms refusal, even when rooms are unknown', async () => {
    readable = [C];
    answers.push(refusal(409, 'hotel.has-rooms'));
    await application(`/hotels/${B}`);
    await remove();

    expect(shows('This hotel cannot be deleted')).toBe(true);
    expect(shows('A hotel with rooms cannot be deleted, also when they are out of use.')).toBe(false);

    type('Hotel B2');
    await press('Save name');

    expect(shows('This hotel cannot be deleted')).toBe(false);
    expect(disabled('Delete hotel')).toBe(true);
    expect(shows('A hotel with rooms cannot be deleted, also when they are out of use.')).toBe(true);
  });

  it('counts a hotel that is not there any more as deleted', async () => {
    answers.push(({ hotelId }) => {
      names.delete(hotelId);
      return refusal(404);
    });
    await application(`/hotels/${B}`);
    await remove();

    expect(shows('Name of the hotel removed: Hotel B')).toBe(true);
    expect(field().value).toBe('');
  });

  it.each([
    ['403', refusal(403), 'You no longer have access to this'],
    ['500', refusal(500), 'Could not delete the hotel'],
    ['a lost answer', { status: 0, body: '' }, 'Could not delete the hotel'],
  ])('keeps the question with its message after %s, and the button tries again', async (_, reply, message) => {
    answers.push(reply);
    await application(`/hotels/${B}`);
    await remove();

    expect(shows(message)).toBe(true);
    await press('Delete hotel');

    expect(writes).toHaveLength(2);
    expect(shows('Name of the hotel removed: Hotel B')).toBe(true);
  });
});

describe('a question about a hotel that somebody else changed', () => {
  it('closes, and has to be asked again about the hotel as it is now', async () => {
    answers.push(() => {
      names.set(B, 'Theirs');
      return refusal(409, 'concurrency-conflict');
    });
    await application(`/hotels/${B}`);
    await remove();

    expect(panel().queryByRole('button', { name: 'Keep hotel' })).toBeNull();
    expect(shows('Look at the present state and confirm again.')).toBe(true);
    expect(writes).toHaveLength(1);

    await remove();
    expect(writes).toHaveLength(2);
    expect(shows('Name of the hotel removed: Theirs')).toBe(true);
  });
});

describe('a comparison of a hotel, after a later action that did not happen', () => {
  const conflict = () => {
    names.set(A, 'Theirs');
    return refusal(409, 'concurrency-conflict');
  };
  const addedAlready = async () => {
    forAll = true;
    answers.push(
      ({ hotelId }) => {
        names.set(hotelId, 'Chestnuts');
        return { status: 0, body: '' };
      },
      refusal(409, 'hotel.already-added'),
    );
    await application('/hotels/new');
    type('Chestnuts');
    await press('Add hotel');
    type('Maples');
    await press('Add hotel');
  };

  it('stays after a save that failed, and the typed name can still be dropped', async () => {
    answers.push(conflict, refusal(500));
    await application(`/hotels/${A}`);
    type('Baltic');
    await press('Save name');
    await press('Save name');

    expect(shows('Could not save the name')).toBe(true);
    expect(shows('Present value: Theirs')).toBe(true);

    await press('Use present values');

    expect(field().value).toBe('Theirs');
    expect(shows('Could not save the name')).toBe(false);
    expect(shows('Present value: Theirs')).toBe(false);
  });

  it('of a hotel added already stays with an empty name', async () => {
    await addedAlready();
    type('');
    await press('Save name');

    expect(shows('Enter the name of the hotel.')).toBe(true);
    expect(shows('This hotel was already added')).toBe(true);
    expect(shows('Present value: Chestnuts')).toBe(true);
    expect(panel().getByRole('button', { name: 'Use present values' })).toBeTruthy();
    expect(writes).toHaveLength(2);
  });

  it('of a hotel added already stays after a save that failed, until a save is done', async () => {
    await addedAlready();
    answers.push(refusal(500));
    await press('Save name');

    expect(shows('Could not save the name')).toBe(true);
    expect(shows('Present value: Chestnuts')).toBe(true);
    expect(panel().getByRole('button', { name: 'Use present values' })).toBeTruthy();

    await press('Save name');

    expect(shows('Present value: Chestnuts')).toBe(false);
    expect(panel().queryByRole('button', { name: 'Use present values' })).toBeNull();
  });
});

describe('a hotel that somebody else deleted', () => {
  const deleted = (id: string) => () => {
    names.delete(id);
    return refusal(409, 'concurrency-conflict');
  };

  it.each([
    [false, 'Name of the hotel removed: Hotel B'],
    [true, 'Hotel deleted: Hotel B'],
  ])('counts as deleted by "Delete hotel" (right for all hotels: %s)', async (all, told) => {
    forAll = all;
    answers.push(deleted(B));
    await application(`/hotels/${B}`);
    await remove();

    expect(shows(told)).toBe(true);
    expect(writes).toHaveLength(1);
  });

  it('is not added again by "Save name", and the typed name stays readable', async () => {
    answers.push(deleted(A));
    await application(`/hotels/${A}`);
    type('Baltic');
    await press('Save name');

    expect(shows('This hotel is no longer in the list')).toBe(true);
    expect(shows('It cannot be saved. What you typed is still here.')).toBe(true);
    expect(field().value).toBe('Baltic');
    expect(disabled('Save name')).toBe(true);
    fireEvent.submit(field().closest('form')!);
    await settle();
    expect(writes).toHaveLength(1);
  });

  it('gives the focus to the heading when the form goes', async () => {
    forAll = true;
    answers.push(() => {
      names.delete(B);
      return refusal(409, 'hotel.has-rooms');
    });
    await application(`/hotels/${B}`);
    await remove();

    expect(shows('This hotel is no longer in the list')).toBe(true);
    expect(document.activeElement?.hasAttribute('data-workspace-header-title')).toBe(true);
  });
});

describe('a failed action on a hotel that was left', () => {
  it('tells a save above the list, with the name the hotel had', async () => {
    const { router } = await application(`/hotels/${A}`);
    const answer = later();
    type('Baltic');
    await press('Save name');
    await act(() => router.navigate({ to: '/hotels/$hotelId', params: { hotelId: B } }));
    await settle();

    await answer(refusal(500) as never);

    expect(toldFailures()).toEqual(['Could not save the nameHotel A']);
    expect(field().value).toBe('Hotel B');
  });

  it('stands only above the button while the panel is open', async () => {
    answers.push(refusal(500));
    await application(`/hotels/${A}`);
    type('Baltic');
    await press('Save name');

    expect(shows('Could not save the name')).toBe(true);
    expect(toldFailures()).toEqual([]);
  });

  it('tells nothing about a name that was saved after the panel was left', async () => {
    const { router } = await application(`/hotels/${A}`);
    const answer = later();
    type('Baltic');
    await press('Save name');
    await act(() => router.navigate({ to: '/hotels' }));

    await answer({ body: {} });

    expect(toldFailures()).toEqual([]);
    expect(at()).toBe('/hotels');
  });

  it('tells a failed adding with the typed name', async () => {
    forAll = true;
    const { router } = await application('/hotels/new');
    const answer = later();
    type('Under the Limes');
    await press('Add hotel');
    await act(() => router.navigate({ to: '/hotels' }));

    await answer({ status: 500, body: {} });

    expect(toldFailures()).toEqual(['Could not save the nameUnder the Limes']);
  });

  it('tells a failed deleting', async () => {
    rooms = {};
    const { router } = await application(`/hotels/${A}`);
    const answer = later();
    await press('Delete hotel');
    await act(() => new Promise((done) => setTimeout(done, 800)));
    await press('Delete hotel');
    await act(() => router.navigate({ to: '/hotels' }));

    await answer({ status: 500, body: {} });

    expect(toldFailures()).toEqual(['Could not delete the hotelHotel A']);
  });
});
