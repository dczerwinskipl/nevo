import { failureAnswer } from '../../../shared/api/answer';
import { repeats, runOperation } from '../../../shared/step/operation';
import { getReservation, type Reservation } from '../read-model';
import { contentOf, outcomeOf, outcomeOfSent, type ActionOutcome } from '../writeOutcome';
import { cancelOperation, confirmNewOperation, confirmOperation, withdrawOperation } from './operations';
import { reserveAgainOperation } from './reserveAgain';

export type ReservationAction = 'confirm' | 'confirmNew' | 'reserveAgain' | 'cancel' | 'withdraw';

const CHANGES = {
  confirm: confirmOperation,
  confirmNew: confirmNewOperation,
  cancel: cancelOperation,
  withdraw: withdrawOperation,
};

/** Sends an action of the step. `undefined`: another operation of the step is running. */
export async function performAction(
  step: string,
  action: ReservationAction,
  shown: Reservation,
): Promise<ActionOutcome | undefined> {
  const { reservationId, hotelId, version } = shown;
  try {
    // One press is one command: the server compares the version and does both changes.
    if (action === 'reserveAgain') {
      const settled = await runOperation(step, reserveAgainOperation, {
        hotelId,
        reservationId,
        newReservationId: crypto.randomUUID(),
        version,
      });
      const outcome = settled && outcomeOfSent(settled);

      return outcome?.kind === 'done' ? { ...outcome, newReservationId: settled!.contents.newReservationId } : outcome;
    }
    const operation = CHANGES[action];
    // An unfinished one is repeated as it was, whatever the reservation looks like by now.
    if (!repeats(step, operation.name)) {
      const present = await getReservation(reservationId);
      if (contentOf(present) !== contentOf(shown)) return { kind: 'changed', present };
    }
    const settled = await runOperation(step, operation, { hotelId, reservationId, version });

    return settled && outcomeOfSent(settled);
  } catch (error) {
    // Only the reading throws, and an ended sign-in goes to who signs in again.
    return outcomeOf(failureAnswer(error));
  }
}
