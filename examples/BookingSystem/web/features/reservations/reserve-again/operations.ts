import type { Operation } from '../../../shared/step/operation';
import { reserveReservationAgain, type ReserveAgain } from '../api';

/**
 * "Reserve again": one command. The id of the new reservation is made with the first press and repeated with the
 * identity of the operation, so that there is never a second new one (S4, K6).
 */
export const reserveAgainOperation: Operation<Omit<ReserveAgain, 'operationId'>> = {
  name: 'reservation.reserve-again',
  send: reserveReservationAgain,
  made: ['newReservationId'],
};
