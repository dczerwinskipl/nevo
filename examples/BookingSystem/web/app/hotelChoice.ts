import type { Hotel } from '../features/hotels/read-model';
import type { Rights } from '../shared/rights';
import { placesFor } from './places';

export interface Choice {
  hotelId: string;
  /** Missing when nobody gave the hotel a name, or the names cannot be read. */
  name?: string;
}

const rightsOf = (rights: Rights) => Object.values(rights).flatMap((module) => module.rights);

export const hasRightForAllHotels = (rights: Rights) => rightsOf(rights).some((right) => right.allHotels);

/** A hotel counts when the user may see at least one place while it is chosen. */
const opensSomething = (rights: Rights, hotelId: string) =>
  placesFor(rights, hotelId).some(
    (place) =>
      place !== 'hotels' ||
      rights.rooms?.rights.some(
        (right) => right.permission === 'hotels.manage' && (right.allHotels || right.hotels.includes(hotelId)),
      ),
  );

/** The hotels of the rights, and with a right for all hotels those of the list: named ones first, by name. */
export function hotelsToChoose(rights: Rights, listed: readonly Hotel[]): Choice[] {
  const ids = new Set([
    ...rightsOf(rights).flatMap((right) => right.hotels),
    ...(hasRightForAllHotels(rights) ? listed.map((hotel) => hotel.hotelId) : []),
  ]);

  return [...ids]
    .filter((hotelId) => opensSomething(rights, hotelId))
    .map((hotelId) => ({ hotelId, name: listed.find((hotel) => hotel.hotelId === hotelId)?.name }))
    .sort((one, other) =>
      one.name && other.name
        ? one.name.localeCompare(other.name, 'pl', { numeric: true })
        : Number(!one.name) - Number(!other.name) || one.hotelId.localeCompare(other.hotelId),
    );
}

/** The one the browser remembers while the user may still choose it, otherwise the first. */
export const chosenHotel = (hotels: readonly Choice[], remembered: string | null): Choice | undefined =>
  hotels.find((hotel) => hotel.hotelId === remembered) ?? hotels[0];
