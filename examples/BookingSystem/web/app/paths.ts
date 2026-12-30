import { withoutSlash } from '../shared/panel/panel';
import { MAY_RESERVE, may, mayAnywhere, mayForAll, type Permission, type Rights } from '../shared/rights';
import { PLACES, type Place } from './places';

export const PATHS = {
  reservations: '/reservations',
  rooms: '/rooms',
  hotels: '/hotels',
} as const satisfies Record<Place, string>;

/** The place an address belongs to; the address of a panel belongs to its list. */
export const placeAt = (pathname: string): Place | undefined =>
  PLACES.find((place) => pathname === PATHS[place] || pathname.startsWith(`${PATHS[place]}/`));

/** Who may open an address of Reservations, for what is after the list: the rights its panel needs. */
function reservationRights(rest: string): readonly Permission[] | undefined {
  if (rest === 'new' || rest === 'new/summary') {
    return MAY_RESERVE;
  }
  // Seeing one reservation; changing its dates is an action.
  return /^[^/]+$/.test(rest)
    ? ['reservations.read']
    : /^(?!new\/)[^/]+\/dates$/.test(rest)
      ? ['reservations.read', 'reservations.manage']
      : undefined;
}

export interface Addressed {
  places: readonly Place[];
  rights: Rights;
  /** The chosen hotel. */
  hotelId?: string;
  /** The reservation whose hotel is known and chosen. */
  shownReservation?: string;
  /** The parameters of the address. */
  search: object;
}

/** Where an address leads instead, and whether it keeps its parameters; `undefined` when the user gets it. */
export function redirectFor(
  pathname: string,
  { places, rights, hotelId, shownReservation, search }: Addressed,
): { to: string; keepSearch?: boolean } | undefined {
  const address = withoutSlash(pathname);
  const start = { to: PATHS[places[0]!] };
  const place = placeAt(address);
  if (!place) {
    return start;
  }
  const rest = address.slice(PATHS[place].length + 1);
  if (place === 'reservations') {
    // Without a hotel there are no reservations to show, and the hotel of one is never asked for.
    if (!hotelId) {
      return start;
    }
    const may_ = (permission: Permission) => may(rights, permission, hotelId);
    const needed = rest ? reservationRights(rest) : [];
    if (!needed) {
      return start;
    }
    const id = rest.split('/')[0];
    // Who may open a reservation is decided with the rights in its hotel, so not before that hotel is known.
    if (rest && id !== 'new' && id !== shownReservation) {
      return needed.every((permission) => mayAnywhere(rights, permission) !== false) ? undefined : start;
    }
    if (!places.includes(place) || !needed.every((permission) => may_(permission) !== false)) {
      return needed === MAY_RESERVE && places.includes(place) ? { to: PATHS.reservations } : start;
    }
    return rest === 'new/summary' && !('stayRoom' in search)
      ? { to: `${PATHS.reservations}/new`, keepSearch: true }
      : undefined;
  }

  if (!places.includes(place) || rest.includes('/')) {
    return start;
  }
  if (place === 'hotels' && rest) {
    const allowed =
      rest === 'new' ? mayForAll(rights, 'hotels.manage') : may(rights, 'hotels.manage', rest);
    return allowed ? undefined : start;
  }
}
