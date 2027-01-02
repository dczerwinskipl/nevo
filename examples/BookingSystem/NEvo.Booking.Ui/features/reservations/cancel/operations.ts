import type { Operation } from '../../../shared/step/operation';
import { cancelReservation, type Change } from '../api';

export const cancelOperation: Operation<Omit<Change, 'operationId'>> = {
  name: 'reservation.cancel',
  send: cancelReservation,
};
