import { describe, expect, it } from 'vitest';

import { mayReserve, type Module, type Permission, type Rights } from '../shared/rights';
import { applicationState, mayIn } from './applicationState';
import { matchedBy, redirectFor } from './paths';
import { placesFor } from './places';
import { createBookingRouter } from './router';

const A = 'hotel-a';
const B = 'hotel-b';
const hotels = [
  { hotelId: A, name: 'Hotel A', version: 'v1' },
  { hotelId: B, name: 'Hotel B', version: 'v2' },
];

const router = createBookingRouter();
const addressed = (address: string) => matchedBy(router, address);

/** `[permission, ...hotels]`, or `[permission]` for all hotels. */
type Given = [Permission | 'maintenance.manage', ...string[]];

const rights = (given: Given[], unknown: Module[] = []): Rights =>
  Object.fromEntries(
    (['rooms', 'availability', 'reservations'] as const)
      .filter((module) => !unknown.includes(module))
      .map((module) => [
        module,
        {
          rights: given
            .filter(([permission]) =>
              module === 'rooms'
                ? /^(rooms|hotels)\./.test(permission)
                : module === 'availability'
                  ? /^(availability|maintenance)\./.test(permission)
                  : permission.startsWith('reservations.'),
            )
            .map(([permission, ...own]) => ({ permission, allHotels: own.length === 0, hotels: own })),
        },
      ]),
  );

const reception = (...own: string[]): Given[] => [
  ['rooms.read', ...own],
  ['availability.read', ...own],
  ['reservations.read', ...own],
  ['reservations.manage', ...own],
];
const manager = (...own: string[]): Given[] => [
  ...reception(...own),
  ['rooms.manage', ...own],
  ['hotels.manage', ...own],
];
const planner = (...own: string[]): Given[] => [
  ['rooms.read', ...own],
  ['availability.read', ...own],
  ['maintenance.manage', ...own],
];

/** Reception in A and manager in B. */
const both: Given[] = reception(A, B).concat([
  ['rooms.manage', B],
  ['hotels.manage', B],
]);

describe('the places by rights', () => {
  it('shows reception of one hotel the place of its work', () => {
    expect(applicationState(rights(reception(A)), hotels, null)).toMatchObject({
      places: ['reservations'],
      hotel: { hotelId: A, name: 'Hotel A' },
      hotels: [{ hotelId: A }],
    });
  });

  it('shows a manager all three', () => {
    expect(placesFor(rights(manager(A)), A)).toEqual(['reservations', 'rooms', 'hotels']);
  });

  it('counts rights in the chosen hotel, except for Hotels', () => {
    expect(placesFor(rights(both), A)).toEqual(['reservations', 'hotels']);
    expect(placesFor(rights(both), B)).toEqual(['reservations', 'rooms', 'hotels']);
  });

  it('takes the hotels of a right for all of them from the list', () => {
    expect(applicationState(rights(manager()), hotels, B)).toMatchObject({
      places: ['reservations', 'rooms', 'hotels'],
      hotels: [{ hotelId: A }, { hotelId: B }],
      hotel: { hotelId: B },
    });
  });

  it('gives no access without a place in any hotel', () => {
    expect(applicationState(rights([]), undefined, null)).toEqual({ kind: 'no-access' });
    expect(applicationState(rights(planner(A)), hotels, null)).toEqual({ kind: 'no-access' });
  });

  it('keeps Reservations while the rights to rooms are unknown, without Rooms and Hotels', () => {
    expect(applicationState(rights(manager(A), ['rooms']), undefined, null)).toMatchObject({
      places: ['reservations'],
    });
  });

  it('keeps all places while the rights to free rooms or to reservations are unknown', () => {
    for (const unknown of ['availability', 'reservations'] as const) {
      expect(placesFor(rights(manager(A), [unknown]), A)).toEqual(['reservations', 'rooms', 'hotels']);
    }
    expect(placesFor(rights(planner(A), ['reservations']), A)).toEqual(['reservations']);
  });

  it('does not say "no access" when nothing known gives a place and something is unknown', () => {
    const all: Module[] = ['rooms', 'availability', 'reservations'];

    expect(applicationState(rights([], all), undefined, null)).toEqual({ kind: 'rights-unchecked' });
    expect(applicationState(rights([], ['reservations']), undefined, null)).toEqual({ kind: 'rights-unchecked' });
  });

  it.each([
    ['a manager', manager(), [], { kind: 'open', places: ['hotels'], hotels: [] }],
    ['somebody who cannot name hotels', reception(), [], { kind: 'no-hotels' }],
    ['a list that cannot be read', manager(), undefined, { kind: 'hotels-unreadable' }],
  ])('has no hotel to choose for %s', (_, given, listed, state) => {
    expect(applicationState(rights(given), listed, null)).toEqual(state);
  });

  it('does not call a list unreadable that was never asked for, while the rights to rooms are unknown', () => {
    const everywhere: Rights = {
      reservations: { rights: [{ permission: 'reservations.read', allHotels: true, hotels: [] }] },
    };

    expect(applicationState(everywhere, undefined, null)).toEqual({ kind: 'rights-unchecked' });
  });

  it.each([
    ['reception', reception(A), [], true],
    ['somebody who may only read reservations', [['reservations.read', A]] as Given[], [], false],
    ['a planner', planner(A), [], false],
    ['a planner while the rights to reservations are unknown', planner(A), ['reservations'] as Module[], true],
  ])('offers a new reservation to %s or not', (_, given, unknown, offered) => {
    expect(mayReserve(mayIn(rights(given, unknown), { hotelId: A }))).toBe(offered);
  });

  it('answers an action for the chosen hotel, and not at all for an unknown module', () => {
    const may = mayIn(rights(both, ['availability']), { hotelId: A });

    expect(may('reservations.manage')).toBe(true);
    expect(may('rooms.manage')).toBe(false);
    expect(may('availability.read')).toBeUndefined();
  });
});

describe('an address', () => {
  /** Where the address leads for somebody with these rights while the hotel A is chosen; `'shown'` when it stays. */
  function at(address: string, given: Given[], more: { unknown?: Module[]; shown?: string; search?: object } = {}) {
    const known = rights(given, more.unknown);
    const redirect = redirectFor(addressed(address), {
      places: placesFor(known, A),
      rights: known,
      hotelId: A,
      shownReservation: more.shown,
      search: more.search ?? {},
    });

    return redirect?.to ?? 'shown';
  }

  const reader: Given[] = [['reservations.read', A]];

  it.each(['/reservations', '/reservations/new', '/reservations/abc', '/reservations/abc/dates'])(
    '%s leads to "Hotels" while there is no hotel to choose',
    (address) => {
      const everywhere = rights(manager());

      expect(redirectFor(addressed(address), { places: ['hotels'], rights: everywhere, search: {} })).toEqual({
        to: '/hotels',
      });
    },
  );

  it.each([
    '/reservations',
    '/reservations/new',
    '/reservations/new/',
    '/reservations/abc',
    '/reservations/abc/dates',
  ])('%s is shown to reception', (address) => {
    expect(at(address, reception(A))).toBe('shown');
  });

  it.each(['/rooms', '/rooms/new', '/rooms/abc', '/hotels', `/hotels/${A}`])('%s is shown to a manager', (address) => {
    expect(at(address, manager(A))).toBe('shown');
  });

  it.each([
    '/',
    '/nothing',
    '/rooms',
    '/rooms/abc',
    '/hotels',
    `/hotels/${A}`,
    '/reservations/a/b',
    '/reservations/new/dates',
    '/reservations/abc/summary',
  ])('%s leads reception to the start page', (address) => {
    expect(at(address, reception(A))).toBe('/reservations');
  });

  it('leads to the first step of a new reservation from a summary without a room', () => {
    expect(at('/reservations/new/summary', reception(A))).toBe('/reservations/new');
    expect(at('/reservations/new/summary', reception(A), { search: { stayRoom: 'r' } })).toBe('shown');
  });

  it.each(['/reservations/new', '/reservations/new/summary'])(
    '%s leads to the list without the rights to reserve',
    (address) => {
      expect(at(address, reader)).toBe('/reservations');
      const unknown = { unknown: ['reservations'] as Module[], search: { stayRoom: 'r' } };
      expect(at(address, planner(A), unknown)).toBe('shown');
    },
  );

  it('opens one reservation without the right to change it, but not its dates', () => {
    expect(at('/reservations/abc', reader)).toBe('shown');
    expect(at('/reservations/abc/dates', reader)).toBe('/reservations');
    expect(at('/reservations/abc/dates', reader, { shown: 'abc' })).toBe('/reservations');
  });

  it('waits for the hotel of a reservation before the rights in it decide', () => {
    const elsewhere: Given[] = [...manager(A), ['reservations.read', B], ['reservations.manage', B]];
    const onlyElsewhere: Given[] = [['rooms.read', A], ['rooms.manage', A], ['reservations.read', B]];

    expect(at('/reservations/abc', onlyElsewhere)).toBe('shown');
    // Now known to be of the chosen hotel, where there is no right.
    expect(at('/reservations/abc', onlyElsewhere, { shown: 'abc' })).toBe('/rooms');
    expect(at('/reservations/abc/dates', elsewhere, { shown: 'abc' })).toBe('shown');
    expect(at('/reservations/abc/dates', onlyElsewhere)).toBe('/rooms');
  });

  it('opens a hotel only to who may name it, and a new one only with the right for all hotels', () => {
    expect(at(`/hotels/${B}`, both)).toBe('shown');
    expect(at(`/hotels/${A}`, both)).toBe('/reservations');
    expect(at('/hotels/new', manager(A))).toBe('/reservations');
    expect(at('/hotels/new', manager())).toBe('shown');
  });

  it('leads to the first place of the user', () => {
    expect(at('/reservations', [['hotels.manage', B]])).toBe('/hotels');
  });
});
