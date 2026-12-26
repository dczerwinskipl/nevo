import { may, mayAnywhere, type Permission, type Rights } from '../shared/rights';

/** The places of the navigation, in its order. The first one the user may see is the start page. */
export const PLACES = ['new-stay', 'reservations', 'rooms', 'hotels'] as const;

export type Place = (typeof PLACES)[number];

/**
 * New stay and Reservations are there when no known answer rules them out; Rooms and Hotels only when the right is
 * known. Rights count in the chosen hotel, except for Hotels, which is about all the hotels of the user.
 */
export function placesFor(rights: Rights, hotelId: string | undefined): Place[] {
  const notRuledOut = (...permissions: Permission[]) =>
    hotelId !== undefined && permissions.every((permission) => may(rights, permission, hotelId) !== false);
  const known = (...permissions: Permission[]) =>
    hotelId !== undefined && permissions.every((permission) => may(rights, permission, hotelId) === true);
  const open: Record<Place, boolean> = {
    'new-stay': notRuledOut('rooms.read', 'availability.read', 'reservations.read', 'reservations.manage'),
    reservations: notRuledOut('reservations.read'),
    rooms: known('rooms.read', 'rooms.manage'),
    hotels: mayAnywhere(rights, 'hotels.manage') === true,
  };

  return PLACES.filter((place) => open[place]);
}
