import type { Operation } from '../../../shared/step/operation';
import { makeReservation, type NewReservation } from '../api';

/** The id of the new reservation is made with the first press and repeated with the identity of the operation. */
export const reserveOperation: Operation<Omit<NewReservation, 'operationId'>> = {
  name: 'reservation.reserve',
  send: makeReservation,
  made: ['reservationId'],
};
