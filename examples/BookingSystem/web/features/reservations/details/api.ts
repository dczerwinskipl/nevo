import { madeUpActs, madeUpReservationAction, type ActionOutcome, type ReservationAction } from '../../../made-up';
import type { Reservation } from '../read-model';

export type { ActionOutcome, ReservationAction };

/**
 * Nothing is sent to the services yet: the actions are played in a made-up state and cannot be used without one. The
 * step "Implement in full" of the Task `reservation-panel` sends them here.
 */
export const actionsAreOffered = () => madeUpActs();

export const sendReservationAction = (action: ReservationAction, reservation: Reservation): Promise<ActionOutcome> =>
  madeUpReservationAction(action, reservation);
