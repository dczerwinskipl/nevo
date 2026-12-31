import { http } from '../../shared/api/http';

export interface NewReservation {
  operationId: string;
  reservationId: string;
  hotelId: string;
  roomId: string;
  start: string;
  end: string;
}

/** UUIDv7 uses 48 timestamp bits and keeps the random UUID's variant and 74 random bits. */
export function operationId() {
  const time = Date.now().toString(16).padStart(12, '0');
  return `${time.slice(0, 8)}-${time.slice(8)}-7${crypto.randomUUID().slice(15)}`;
}

export interface Change {
  reservationId: string;
  version: string;
  operationId: string;
}

export const confirmReservation = (request: Change) => http.post('/reservations/confirm', request);

export const cancelReservation = (request: Change) => http.post('/reservations/cancel', request);

export const proposeReservationDates = (request: Change & { start: string; end: string }) =>
  http.post('/reservations/change-period', request);

export const withdrawReservationChange = (request: Change) => http.post('/reservations/withdraw-change', request);

export const makeReservation = (reservation: NewReservation) => http.post('/reservations', reservation);
