import { madeUpReservationWrite } from '../../made-up';
import { http } from '../../shared/api/http';

export interface NewReservation {
  reservationId: string;
  hotelId: string;
  roomId: string;
  start: string;
  end: string;
}

export const confirmReservation = (reservationId: string) =>
  madeUpReservationWrite({ kind: 'confirm', reservationId }, () =>
    http.post('/reservations/confirm', { reservationId }),
  );

export const cancelReservation = (reservationId: string) =>
  madeUpReservationWrite({ kind: 'cancel', reservationId }, () =>
    http.post('/reservations/cancel', { reservationId }),
  );

export const proposeReservationDates = (reservationId: string, start: string, end: string) =>
  madeUpReservationWrite({ kind: 'changePeriod', reservationId, start, end }, () =>
    http.post('/reservations/change-period', { reservationId, start, end }),
  );

export const withdrawReservationChange = (reservationId: string) =>
  madeUpReservationWrite({ kind: 'withdrawChange', reservationId }, () =>
    http.post('/reservations/withdraw-change', { reservationId }),
  );

/** The caller chooses the id, so that sending the same one again makes no second reservation. */
export const makeReservation = (reservation: NewReservation, roomName?: string) =>
  madeUpReservationWrite({ kind: 'reserve', ...reservation, roomName }, () => http.post('/reservations', reservation));
