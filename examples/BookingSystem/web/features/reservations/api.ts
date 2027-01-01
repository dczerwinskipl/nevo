import { http } from '../../shared/api/http';

export { operationId } from '../../shared/api/operation';

export interface NewReservation {
  operationId: string;
  reservationId: string;
  hotelId: string;
  roomId: string;
  start: string;
  end: string;
}

export interface Change {
  hotelId: string;
  reservationId: string;
  version: string;
  operationId: string;
}

export interface ReserveAgain {
  hotelId: string;
  reservationId: string;
  newReservationId: string;
  version: string;
  operationId: string;
}

export const reserveReservationAgain = (command: ReserveAgain) => http.post('/reservations/reserve-again', command);

export const confirmReservation = (request: Change) => http.post('/reservations/confirm', request);

export const cancelReservation = (request: Change) => http.post('/reservations/cancel', request);

export const proposeReservationDates = (request: Change & { start: string; end: string }) =>
  http.post('/reservations/change-period', request);

export const withdrawReservationChange = (request: Change) => http.post('/reservations/withdraw-change', request);

export const makeReservation = (reservation: NewReservation) => http.post('/reservations', reservation);
