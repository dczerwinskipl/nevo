import { getReservation, type Reservation } from '../read-model';
import { cancelReservation, confirmReservation, withdrawReservationChange } from '../api';
import { contentOf, outcomeOf, type ActionOutcome } from '../writeOutcome';
import { reserveAgain } from './reserveAgain';

export type ReservationAction = 'confirm' | 'reserveAgain' | 'cancel' | 'withdraw';

export interface Attempt {
  action: ReservationAction;
  shown: Reservation;
  operationId: string;
}

export async function performAction(
  { action, shown, operationId }: Attempt,
  retry: boolean,
): Promise<ActionOutcome> {
  let sending = false;
  try {
    // One press is one command: the server compares the version and does both changes.
    if (action === 'reserveAgain') {
      sending = true;
      return { kind: 'done', newReservationId: await reserveAgain(shown) };
    }
    if (!retry) {
      const present = await getReservation(shown.reservationId);
      if (contentOf(present) !== contentOf(shown)) return { kind: 'changed', present };
    }
    const request = { hotelId: shown.hotelId, operationId, reservationId: shown.reservationId, version: shown.version };
    sending = true;
    if (action === 'confirm') {
      await confirmReservation(request);
    } else if (action === 'withdraw') {
      await withdrawReservationChange(request);
    } else {
      await cancelReservation(request);
    }

    return { kind: 'done' };
  } catch (error) {
    const outcome = outcomeOf(error);

    return outcome.kind === 'failed' ? { ...outcome, unanswered: sending } : outcome;
  }
}
