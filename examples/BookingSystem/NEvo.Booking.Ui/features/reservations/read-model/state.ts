import type { Reservation } from './types';

/** A confirmation that is waited for: how long there is left, or that the time ran out. */
export interface Deadline {
  confirmBy: number;
  left: number;
}

export type ReservationState =
  | { kind: 'cancelled' }
  | { kind: 'confirmed' }
  | ({ kind: 'unconfirmed' | 'newDates' } & Deadline);

/** The moment until which something of the reservation has to be confirmed. New days count before the present ones. */
export function confirmByOf({ status, confirmBy, proposal }: Reservation): number | undefined {
  if (status === 'Cancelled') {
    return undefined;
  }
  const until = proposal?.confirmBy ?? (status === 'Pending' ? confirmBy : null);

  return until ? Date.parse(until) : undefined;
}

export function stateOf(reservation: Reservation, now: number): ReservationState {
  if (reservation.status === 'Cancelled') {
    return { kind: 'cancelled' };
  }
  const confirmBy = confirmByOf(reservation);

  return confirmBy === undefined
    ? { kind: 'confirmed' }
    : { kind: reservation.proposal ? 'newDates' : 'unconfirmed', confirmBy, left: Math.max(confirmBy - now, 0) };
}

/** Time that is left as `m:ss`; a started second still counts. */
export function leftText(left: number) {
  const seconds = Math.ceil(left / 1000);

  return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`;
}
