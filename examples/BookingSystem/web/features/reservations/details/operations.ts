import type { Operation } from '../../../shared/step/operation';
import { cancelReservation, confirmReservation, withdrawReservationChange, type Change } from '../api';

type Contents = Omit<Change, 'operationId'>;

export const confirmOperation: Operation<Contents> = { name: 'reservation.confirm', send: confirmReservation };

/** The same request for a proposal, under its own name: it is another button, and never repeats the other one (N3). */
export const confirmNewOperation: Operation<Contents> = { name: 'reservation.confirmNew', send: confirmReservation };

export const cancelOperation: Operation<Contents> = { name: 'reservation.cancel', send: cancelReservation };

export const withdrawOperation: Operation<Contents> = { name: 'reservation.withdraw', send: withdrawReservationChange };
