import { getReservation, type Reservation } from '../read-model';
import { cancelReservation, confirmReservation, makeReservation, withdrawReservationChange } from '../api';
import { answerOf, contentOf, outcomeOf, type ActionOutcome } from '../writeOutcome';

export type ReservationAction = 'confirm' | 'reserveAgain' | 'cancel' | 'withdraw';

/**
 * The ids of new reservations that were asked for and not yet seen through. A repeated "Reserve again" sends the same
 * one, also after the panel was closed, so that a lost answer does not end in two reservations.
 */
const askedFor = new Map<string, string>();

/** Makes the new reservation for "Reserve again", and answers its id. */
async function makeNew(shown: Reservation): Promise<string> {
  const { reservationId, hotelId, roomId, start, end } = shown;
  const newReservationId = askedFor.get(reservationId) ?? crypto.randomUUID();
  askedFor.set(reservationId, newReservationId);
  try {
    await makeReservation({ reservationId: newReservationId, hotelId, roomId, start, end });
  } catch (error) {
    if (answerOf(error).data?.nevoCode !== 'reservation.already-made') {
      throw error;
    }
    // Made by an earlier press whose answer was lost. When it was cancelled since, it holds nothing: a new one is made.
    if ((await getReservation(newReservationId, hotelId)).status === 'Cancelled') {
      askedFor.delete(reservationId);
      return makeNew(shown);
    }
  }

  return newReservationId;
}

async function reserveAgain(shown: Reservation): Promise<ActionOutcome> {
  const { reservationId, hotelId } = shown;
  const newReservationId = await makeNew(shown);

  // The former one goes only now that the new one exists, and only when nobody has touched it meanwhile.
  let oldKept = false;
  try {
    const present = await getReservation(reservationId, hotelId);
    if (present.status !== 'Cancelled') {
      if (contentOf(present) === contentOf(shown)) {
        await cancelReservation(reservationId);
      } else {
        oldKept = true;
      }
    }
  } catch (error) {
    oldKept = answerOf(error).data?.nevoCode !== 'reservation.cancelled';
  }
  askedFor.delete(reservationId);

  return { kind: 'done', newReservationId, oldKept };
}

/** Whether the reservation read from the server is what the user's own earlier unanswered press was to do. */
function matchesUnanswered(action: ReservationAction, shown: Reservation, present: Reservation) {
  if (action === 'cancel') {
    return present.status === 'Cancelled';
  }
  if (action === 'withdraw') {
    return (
      present.proposal === null &&
      present.status === shown.status &&
      present.start === shown.start &&
      present.end === shown.end &&
      present.confirmBy === shown.confirmBy
    );
  }
  if (action === 'confirm') {
    return (
      present.status === 'Confirmed' &&
      present.proposal === null &&
      (shown.proposal
        ? present.start === shown.proposal.start && present.end === shown.proposal.end
        : present.start === shown.start && present.end === shown.end)
    );
  }

  return false;
}

/**
 * One action on a reservation as it is on the screen: the present state is read first, and when it is another one,
 * nothing is sent. `unanswered`: the action that was sent from here before and got no answer.
 */
export async function performAction(
  action: ReservationAction,
  shown: Reservation,
  unanswered?: ReservationAction,
): Promise<ActionOutcome> {
  let sending = false;
  try {
    const present = await getReservation(shown.reservationId, shown.hotelId);
    if (contentOf(present) !== contentOf(shown)) {
      // Not a change by somebody else when it is what the user's own press was to do.
      return action === unanswered && matchesUnanswered(action, shown, present)
        ? { kind: 'done', present }
        : { kind: 'changed', present };
    }
    if (action === 'reserveAgain') {
      return await reserveAgain(shown);
    }
    sending = true;
    if (action === 'confirm') {
      await confirmReservation(shown.reservationId);
    } else if (action === 'withdraw') {
      await withdrawReservationChange(shown.reservationId);
    } else {
      await cancelReservation(shown.reservationId);
    }

    return { kind: 'done' };
  } catch (error) {
    const outcome = outcomeOf(error);

    return outcome.kind === 'failed' ? { ...outcome, unanswered: sending } : outcome;
  }
}
