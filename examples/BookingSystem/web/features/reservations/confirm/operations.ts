import type { Operation } from '../../../shared/step/operation';
import { confirmReservation, type Change } from '../api';

type Contents = Omit<Change, 'operationId'>;

export const confirmOperation: Operation<Contents> = { name: 'reservation.confirm', send: confirmReservation };

/** The same request for a proposal, under its own name: it is another button, and never repeats the other one (N3). */
export const confirmNewOperation: Operation<Contents> = { name: 'reservation.confirmNew', send: confirmReservation };
