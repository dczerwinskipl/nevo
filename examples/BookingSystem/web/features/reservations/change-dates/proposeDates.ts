import { failureAnswer } from '../../../shared/api/answer';
import { runOperation } from '../../../shared/step/operation';
import { getReservation, type Reservation } from '../read-model';
import { contentOf, outcomeOf, outcomeOfSent, type ActionOutcome } from '../writeOutcome';
import { holdDatesOperation } from './operations';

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
 * meanwhile. An unfinished one is repeated unchanged, without a reading. `undefined`: another operation is running.
 */
export async function proposeDates(
  step: string,
  shown: Reservation,
  period: ProposedPeriod,
  retry: boolean,
): Promise<ActionOutcome | undefined> {
  try {
    if (!retry) {
      const present = await getReservation(shown.reservationId);
      if (contentOf(present) !== contentOf(shown)) return { kind: 'changed', present };
    }
    const { hotelId, reservationId, version } = shown;
    const settled = await runOperation(step, holdDatesOperation, { ...period, hotelId, reservationId, version });

    return settled && outcomeOfSent(settled);
  } catch (error) {
    // Only the reading throws, and an ended sign-in goes to who signs in again.
    return outcomeOf(failureAnswer(error));
  }
}
