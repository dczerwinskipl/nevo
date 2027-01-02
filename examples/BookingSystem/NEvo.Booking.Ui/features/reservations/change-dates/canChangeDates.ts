import { stateOf, type Reservation } from '../read-model';

/**
 * Whether "Change dates" or "Choose new dates" can be opened for this reservation.
 * Cancelled, ended, expired-unconfirmed, and active-proposal states do not offer it.
 */
export function canChangeDates(reservation: Reservation, now: number, today: string): boolean {
  const state = stateOf(reservation, now);
  if (state.kind === 'cancelled') {
    return false;
  }
  if (state.kind === 'confirmed') {
    return reservation.end > today;
  }
  if (state.kind === 'unconfirmed') {
    return state.left > 0;
  }

  return state.left === 0;
}
