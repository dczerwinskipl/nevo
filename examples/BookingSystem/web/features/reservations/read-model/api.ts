import { http } from '../../../shared/api/http';
import type { Reservation, ReservationPage, ReservationQuery } from './types';

/** The reservations of a hotel for a place on the screen (R5). */
export const findReservations = (query: ReservationQuery): Promise<ReservationPage> => {
  const { hotelId, view, roomId, start, end, skip, take } = query;
  const parameters = new URLSearchParams({ hotelId, view, skip: String(skip), take: String(take) });
  for (const [name, value] of Object.entries({ roomId, start, end })) {
    if (value) {
      parameters.set(name, value);
    }
  }

  return http.get<ReservationPage>(`/reservations/find?${parameters}`);
};

/** One reservation by its id (R6). */
export const getReservation = (reservationId: string): Promise<Reservation> =>
  http.get<Reservation>(`/reservations/${encodeURIComponent(reservationId)}`);
