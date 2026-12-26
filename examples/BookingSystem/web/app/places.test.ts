import { describe, expect, it } from 'vitest';

import { mayReserve, type Module, type Permission, type Rights } from '../shared/rights';
import { applicationState, mayIn } from './applicationState';
import { redirectFor } from './paths';
import { placesFor } from './places';

const A = 'hotel-a';
const B = 'hotel-b';
const hotels = [
  { hotelId: A, name: 'Hotel A' },
  { hotelId: B, name: 'Hotel B' },
];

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
  const places = placesFor(rights(planner(A), ['reservations']), A);
  const mayNot = mayIn(rights(planner(A)), { hotelId: A });
  const may = mayIn(rights(reception(A)), { hotelId: A });

  it.each(['/reservations', '/reservations/abc', '/reservations/new', '/reservations/new/'])('%s is shown', (address) => {
    expect(redirectFor(address, places, may)).toBeUndefined();
  });

  it.each(['/', '/rooms', '/nothing', '/reservations/a/b'])('%s leads to the start page', (address) => {
    expect(redirectFor(address, places, may)).toBe('/reservations');
  });

  it.each(['/reservations/new', '/reservations/new/'])('%s leads to the list without the rights to reserve', (address) => {
    expect(redirectFor(address, places, mayNot)).toBe('/reservations');
  });

  it('under a place without pages of its own leads to the start page', () => {
    expect(redirectFor('/hotels/x', ['reservations', 'hotels'], may)).toBe('/reservations');
  });

  it('leads to the first place of the user', () => {
    expect(redirectFor('/reservations', ['hotels'], may)).toBe('/hotels');
  });
});
