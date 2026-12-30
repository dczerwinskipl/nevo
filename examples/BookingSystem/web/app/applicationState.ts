import type { Hotel } from '../features/hotels/read-model';
import { may, mayAnywhere, type Rights } from '../shared/rights';
import { chosenHotel, hasRightForAllHotels, hotelsToChoose, type Choice } from './hotelChoice';
import { placesFor, type Place } from './places';

export type ApplicationState =
  /** Instead of the places, a page that fills the window. */
  | { kind: 'no-access' | 'rights-unchecked' | 'hotels-unreadable' | 'no-hotels' }
  | { kind: 'open'; places: Place[]; hotels: Choice[]; hotel?: Choice };

/** What the user gets to see, from what could be read. */
export function applicationState(
  rights: Rights,
  /** `undefined`: the list could not be read, or nobody may read it. */
  listed: readonly Hotel[] | undefined,
  /** The hotels the user had or wants, the closest first. */
  ...preferred: (string | null | undefined)[]
): ApplicationState {
  const hotels = hotelsToChoose(rights, listed ?? []);
  const hotel = chosenHotel(hotels, ...preferred);
  const unknown = !rights.rooms || !rights.availability || !rights.reservations;

  // With a right for all hotels and none named in any right, the hotels come only from the list.
  if (!hotel && hasRightForAllHotels(rights)) {
    if (!listed) {
      // Without the rights to rooms nobody asked for the list.
      return { kind: rights.rooms ? 'hotels-unreadable' : 'rights-unchecked' };
    }
    return mayAnywhere(rights, 'hotels.manage')
      ? { kind: 'open', places: ['hotels'], hotels }
      : { kind: 'no-hotels' };
  }

  const places = placesFor(rights, hotel?.hotelId);

  return places.length
    ? { kind: 'open', places, hotels, hotel }
    : { kind: unknown ? 'rights-unchecked' : 'no-access' };
}

/** What a page may ask about the chosen hotel. */
export const mayIn = (rights: Rights, hotel: Choice | undefined) => (permission: Parameters<typeof may>[1]) =>
  hotel ? may(rights, permission, hotel.hotelId) : false;
