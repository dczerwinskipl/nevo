import { useHotel } from '../../../shared/hotel';
import { confirmByOf, useClock, useRoomReservations, type Reservation } from '../read-model';
import { blockedNights } from './blockedNights';

/** Nights of this room that cannot be chosen in the calendar of "Change dates". */
export function useBlockedNights(row: Reservation) {
  const { hotelId } = useHotel();
  const clock = useClock(confirmByOf(row));
  const rows = useRoomReservations(hotelId, row.roomId);

  return blockedNights(row, rows ?? [], clock);
}
