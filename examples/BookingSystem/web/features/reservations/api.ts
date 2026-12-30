import { http } from '../../shared/api/http';

export interface NewReservation {
  reservationId: string;
  hotelId: string;
  roomId: string;
  start: string;
  end: string;
}

export const confirmReservation = (reservationId: string) => http.post('/reservations/confirm', { reservationId });

export const cancelReservation = (reservationId: string) => http.post('/reservations/cancel', { reservationId });

export const proposeReservationDates = (reservationId: string, start: string, end: string) =>
  http.post('/reservations/change-period', { reservationId, start, end });

export const withdrawReservationChange = (reservationId: string) =>
  http.post('/reservations/withdraw-change', { reservationId });

/** The caller chooses the id, so that sending the same one again makes no second reservation. */
export const makeReservation = (reservation: NewReservation) => http.post('/reservations', reservation);
