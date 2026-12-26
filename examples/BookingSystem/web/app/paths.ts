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
