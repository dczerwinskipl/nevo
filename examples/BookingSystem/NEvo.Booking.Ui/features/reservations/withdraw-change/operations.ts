import type { Operation } from '../../../shared/step/operation';
import { withdrawReservationChange, type Change } from '../api';

export const withdrawOperation: Operation<Omit<Change, 'operationId'>> = {
  name: 'reservation.withdraw',
  send: withdrawReservationChange,
};
