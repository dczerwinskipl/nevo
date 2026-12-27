import { madeUpReservation, madeUpReservations } from '../../../made-up';
import { http } from '../../../shared/api/http';
import type { Reservation, ReservationPage, ReservationQuery } from './types';

/** The reservations of a hotel for a place on the screen (R5). */
export const findReservations = (query: ReservationQuery): Promise<ReservationPage> =>
  madeUpReservations(query, () => {
    const { hotelId, view, roomId, start, end, skip, take } = query;
    const parameters = new URLSearchParams({ hotelId, view, skip: String(skip), take: String(take) });
    for (const [name, value] of Object.entries({ roomId, start, end })) {
      if (value) {
        parameters.set(name, value);
      }
    }

    return http.get<ReservationPage>(`/reservations/find?${parameters}`);
  });

/** One reservation by its id (R6). The hotel is the chosen one, and only made-up data needs it. */
export const getReservation = (reservationId: string, chosenHotelId: string): Promise<Reservation> =>
  madeUpReservation(reservationId, chosenHotelId, () =>
    http.get<Reservation>(`/reservations/${encodeURIComponent(reservationId)}`),
  );
