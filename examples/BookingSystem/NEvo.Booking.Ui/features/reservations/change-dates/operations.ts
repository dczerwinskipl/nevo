import type { Operation } from '../../../shared/step/operation';
import { proposeReservationDates, type Change } from '../api';

export const holdDatesOperation: Operation<Omit<Change, 'operationId'> & { start: string; end: string }> = {
  name: 'reservation.dates',
  send: proposeReservationDates,
};
