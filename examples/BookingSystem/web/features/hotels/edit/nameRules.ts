import type { HotelName } from '../../../shared/hotel';

const LONGEST = 100;

/** Why a name, spaces at its ends cut off, cannot be saved. */
export const nameError = (name: string) => (!name ? 'empty' : name.length > LONGEST ? 'long' : undefined);

/** Another hotel has this name: a hint, not a refusal. */
export const isTaken = (name: string, hotels: readonly HotelName[], own?: string) =>
  hotels.some((hotel) => hotel.hotelId !== own && hotel.name === name);
