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

/** Which route answers an address, and its parameters. */
export interface Matched {
  /** Missing when nothing answers the address. */
  route?: string;
  params: Partial<Record<string, string>>;
}

interface Matching {
  getMatchedRoutes: (
    pathname: string,
  ) => readonly [unknown, Record<string, string>, { fullPath: string } | undefined];
}

export function matchedBy(router: Matching, pathname: string): Matched {
  const [, params, found] = router.getMatchedRoutes(pathname);

  // What is left over, `**`, is a part of the address that the route does not answer.
  return found && !params['**'] ? { route: found.fullPath, params } : { params };
}

/** Who may open an address of Reservations: for a panel the rights it needs. */
const RESERVATION_RIGHTS: Partial<Record<string, readonly Permission[]>> = {
  '/reservations': [],
  '/reservations/new': MAY_RESERVE,
  '/reservations/new/summary': MAY_RESERVE,
  // Seeing one reservation; changing its dates is an action.
  '/reservations/$reservationId': ['reservations.read'],
  '/reservations/$reservationId/dates': ['reservations.read', 'reservations.manage'],
};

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
  { route, params }: Matched,
  { places, rights, hotelId, shownReservation, search }: Addressed,
): { to: (typeof PATHS)[Place] | '/reservations/new'; keepSearch?: boolean } | undefined {
  const start = { to: PATHS[places[0]!] };
  const place = route === undefined ? undefined : placeAt(route);
  if (route === undefined || !place) {
    return start;
  }
  if (place === 'reservations') {
    // Without a hotel there are no reservations to show, and the hotel of one is never asked for.
    const needed = RESERVATION_RIGHTS[route];
    const id = params.reservationId;
    // `new/dates` is not a reservation.
    if (!hotelId || !needed || id === 'new') {
      return start;
    }
    // Who may open a reservation is decided with the rights in its hotel, so not before that hotel is known.
    if (id !== undefined && id !== shownReservation) {
      return needed.every((permission) => mayAnywhere(rights, permission) !== false) ? undefined : start;
    }
    if (!places.includes(place) || !needed.every((permission) => may(rights, permission, hotelId) !== false)) {
      return needed === MAY_RESERVE && places.includes(place) ? { to: PATHS.reservations } : start;
    }
    return route === '/reservations/new/summary' && !('stayRoom' in search)
      ? { to: '/reservations/new', keepSearch: true }
      : undefined;
  }

  if (!places.includes(place)) {
    return start;
  }
  const { hotelId: addressed } = params;
  if (place === 'hotels' && addressed !== undefined) {
    const allowed =
      addressed === 'new' ? mayForAll(rights, 'hotels.manage') : may(rights, 'hotels.manage', addressed);

    return allowed ? undefined : start;
  }
}

/** The step of a panel that an address asks for and that has entries to keep, as the store names it. */
export function draftStepOf({ route, params }: Matched): string | undefined {
  switch (route) {
    case '/rooms/$roomId':
      return `room:${params.roomId}/room`;
    case '/hotels/$hotelId':
      return `hotel:${params.hotelId}/hotel`;
    case '/reservations/$reservationId/dates':
      return `reservation:${params.reservationId}/dates`;
  }
}
