import { PLACES, type Place } from './places';

export const PATHS = {
  'new-stay': '/new-stay',
  reservations: '/reservations',
  rooms: '/rooms',
  hotels: '/hotels',
} as const satisfies Record<Place, string>;

/** The place an address belongs to; the page of one reservation belongs to Reservations. */
export const placeAt = (pathname: string): Place | undefined =>
  PLACES.find((place) => pathname === PATHS[place] || pathname.startsWith(`${PATHS[place]}/`));
