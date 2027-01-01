import type { Operation } from '../../../shared/step/operation';
import { cancelReservation, confirmReservation, withdrawReservationChange, type Change } from '../api';

type Contents = Omit<Change, 'operationId'>;

export const confirmOperation: Operation<Contents> = { name: 'reservation.confirm', send: confirmReservation };

export const cancelOperation: Operation<Contents> = { name: 'reservation.cancel', send: cancelReservation };

export const withdrawOperation: Operation<Contents> = { name: 'reservation.withdraw', send: withdrawReservationChange };
