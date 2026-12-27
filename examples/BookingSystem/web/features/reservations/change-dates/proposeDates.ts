import { proposeReservationDates } from '../api';
import { contentOf, outcomeOf, type ActionOutcome } from '../details/performAction';
import { getReservation, type Reservation } from '../read-model';

export interface ProposedPeriod {
  start: string;
  end: string;
}

/**
 * Proposes new dates for a reservation: reads the present state first, and sends nothing if somebody changed it
 * meanwhile. `unanswered`: the period that was sent before and got no answer.
 */
export async function proposeDates(
  shown: Reservation,
  period: ProposedPeriod,
  unanswered?: ProposedPeriod,
): Promise<ActionOutcome> {
  let sending = false;
  try {
    const present = await getReservation(shown.reservationId, shown.hotelId);
    if (contentOf(present) !== contentOf(shown)) {
      const ownSucceeded =
        unanswered !== undefined &&
        unanswered.start === period.start &&
        unanswered.end === period.end &&
        present.status === shown.status &&
        present.start === shown.start &&
        present.end === shown.end &&
        present.proposal?.start === period.start &&
        present.proposal?.end === period.end;

      return ownSucceeded ? { kind: 'done', present } : { kind: 'changed', present };
    }
    sending = true;
    await proposeReservationDates(shown.reservationId, period.start, period.end);

    return { kind: 'done' };
  } catch (error) {
    const outcome = outcomeOf(error);

    return outcome.kind === 'failed' ? { ...outcome, unanswered: sending } : outcome;
  }
}
