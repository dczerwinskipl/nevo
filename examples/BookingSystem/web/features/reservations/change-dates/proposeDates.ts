import { proposeReservationDates } from '../api';
import { getReservation, type Reservation } from '../read-model';
import { contentOf, outcomeOf, type ActionOutcome } from '../writeOutcome';

export interface ProposedPeriod {
  start: string;
  end: string;
}

export const samePeriod = (a: ProposedPeriod | undefined, b: ProposedPeriod | undefined) =>
  a !== undefined && b !== undefined && a.start === b.start && a.end === b.end;

/**
 * Whether `present` carries the user's own unanswered proposal on top of `shown`, and it is still what they want: with
 * other days `chosen` since, it is a state to look at like any other (K8).
 */
export function matchesOwnProposal(
  unanswered: ProposedPeriod | undefined,
  chosen: ProposedPeriod | undefined,
  shown: Reservation,
  present: Reservation,
): boolean {
  return (
    unanswered !== undefined &&
    samePeriod(unanswered, chosen) &&
    present.status === shown.status &&
    present.start === shown.start &&
    present.end === shown.end &&
    present.proposal?.start === unanswered.start &&
    present.proposal?.end === unanswered.end
  );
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
    const present = await getReservation(shown.reservationId);
    if (contentOf(present) !== contentOf(shown)) {
      return matchesOwnProposal(unanswered, period, shown, present)
        ? { kind: 'done', present }
        : { kind: 'changed', present };
    }
    sending = true;
    await proposeReservationDates(shown.reservationId, period.start, period.end);

    return { kind: 'done' };
  } catch (error) {
    const outcome = outcomeOf(error);

    return outcome.kind === 'failed' ? { ...outcome, unanswered: sending } : outcome;
  }
}
