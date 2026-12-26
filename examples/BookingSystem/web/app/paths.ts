import { mayReserve, type Permission } from '../shared/rights';
import { PLACES, type Place } from './places';

export const PATHS = {
  reservations: '/reservations',
  rooms: '/rooms',
  hotels: '/hotels',
} as const satisfies Record<Place, string>;

/** A screen of Reservations, opened by its button; not a place of the navigation. */
export const NEW_STAY = '/reservations/new';

/** The place an address belongs to; a new stay and the page of one reservation belong to Reservations. */
export const placeAt = (pathname: string): Place | undefined =>
  PLACES.find((place) => pathname === PATHS[place] || pathname.startsWith(`${PATHS[place]}/`));

/** The pages there are: the places, and under Reservations one more step, a new stay or one reservation. */
const hasPage = (address: string) =>
  Object.values<string>(PATHS).includes(address) || /^\/reservations\/[^/]+$/.test(address);

/** Where an address leads instead, when the user does not get its page; `undefined` when they do. */
export function redirectFor(
  pathname: string,
  places: readonly Place[],
  may: (permission: Permission) => boolean | undefined,
): string | undefined {
  // The router also takes an address with a slash at its end.
  const address = pathname.replace(/(.)\/$/, '$1');
  const place = placeAt(address);
  if (!place || !places.includes(place) || !hasPage(address)) {
    return PATHS[places[0]!];
  }
  // A new stay needs more rights than the place it is part of.
  if (address === NEW_STAY && !mayReserve(may)) {
    return PATHS.reservations;
  }
}
