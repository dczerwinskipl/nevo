import { canChangeDates } from '../canChangeDates';
import { stateOf, type Reservation } from '../read-model';

/** What "Change dates" can do now (N6). Only `open` can send the chosen days. */
export type DatesStep =
  | { kind: 'open' }
  | { kind: 'not-now' }
  | { kind: 'never'; why: 'cancelled' | 'over' | 'ran-out' };

export function datesStepOf(reservation: Reservation, now: number, today: string): DatesStep {
  if (canChangeDates(reservation, now, today)) {
    return { kind: 'open' };
  }
  const state = stateOf(reservation, now);
  if (state.kind === 'newDates') {
    return { kind: 'not-now' };
  }

  return {
    kind: 'never',
    why: state.kind === 'cancelled' ? 'cancelled' : state.kind === 'confirmed' ? 'over' : 'ran-out',
  };
}
