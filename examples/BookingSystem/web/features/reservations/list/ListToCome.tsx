import { isNotFound } from '../../../shared/api/refusal';
import { useHotel } from '../../../shared/hotel';
import { useReservation } from '../read-model';
import { RowPlaceholders } from './RowPlaceholders';

/**
 * Stands behind the panel of a reservation while the chosen hotel gives no right to reservations, so its list is neither
 * read nor shown: grey lines while the list of the reservation's hotel may still come, nothing when it cannot. The panel
 * says what happened.
 */
export function ListToCome({ reservationId }: { reservationId: string }) {
  const { hotelId, hotels } = useHotel();
  // The reading of the panel, not one more.
  const { reservation, error } = useReservation(reservationId, hotelId);
  const never =
    isNotFound(error) ||
    (reservation ? !hotels.some((hotel) => hotel.hotelId === reservation.hotelId) : error !== null);

  return never ? null : (
    <div className="grid gap-2">
      <RowPlaceholders />
    </div>
  );
}
