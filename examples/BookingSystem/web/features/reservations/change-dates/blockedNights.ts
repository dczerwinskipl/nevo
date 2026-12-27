import { takenNights } from '../details/takenNights';
import type { Reservation } from '../read-model';

/**
 * Nights that cannot be chosen as part of new dates for this reservation: its present stay, its proposal if still held,
 * and the taken nights of other reservations of the same room. A period may still begin on a day of departure and end
 * on a day of arrival, because departure days are not nights.
 */
export function blockedNights(
  reservation: Reservation,
  roomReservations: readonly Reservation[],
  now: number,
): ReadonlySet<string> {
  // The present stay is always blocked even when the reservation itself is Pending and its hold has ended.
  const ownAsConfirmed: Reservation = { ...reservation, status: 'Confirmed' };
  const others = roomReservations.filter((row) => row.reservationId !== reservation.reservationId);

  return takenNights([ownAsConfirmed, ...others], '', now);
}
