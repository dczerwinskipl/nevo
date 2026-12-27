import { madeUpReservationWrite, type NewReservation } from '../../made-up';
import { http } from '../../shared/api/http';

export type { NewReservation };
export { canPreviewReserve, previewReserve } from '../../made-up';

export const confirmReservation = (reservationId: string) =>
  madeUpReservationWrite({ kind: 'confirm', reservationId }, () =>
    http.post('/reservations/confirm', { reservationId }),
  );

export const cancelReservation = (reservationId: string) =>
  madeUpReservationWrite({ kind: 'cancel', reservationId }, () =>
    http.post('/reservations/cancel', { reservationId }),
  );

/** The caller chooses the id, so that sending the same one again makes no second reservation. */
export const makeReservation = (reservation: NewReservation) =>
  madeUpReservationWrite({ kind: 'reserve', ...reservation }, () => http.post('/reservations', reservation));
