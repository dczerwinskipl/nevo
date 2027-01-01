import { getReservation, type Reservation } from '../read-model';
import { operationId, cancelReservation, confirmReservation, makeReservation, withdrawReservationChange } from '../api';
import { answerOf, contentOf, outcomeOf, type ActionOutcome } from '../writeOutcome';

export type ReservationAction = 'confirm' | 'reserveAgain' | 'cancel' | 'withdraw';

/**
 * The ids of new reservations that were asked for and not yet seen through. A repeated "Reserve again" sends the same
 * one, also after the panel was closed, so that a lost answer does not end in two reservations.
 */
const askedFor = new Map<string, { reservationId: string; operationId: string }>();

/** Makes the new reservation for "Reserve again", and answers its id. */
async function makeNew(shown: Reservation): Promise<string> {
  const { reservationId, hotelId, roomId, start, end } = shown;
  const ids = askedFor.get(reservationId) ?? { reservationId: crypto.randomUUID(), operationId: operationId() };
  const newReservationId = ids.reservationId;
  askedFor.set(reservationId, ids);
  try {
    await makeReservation({ ...ids, hotelId, roomId, start, end });
  } catch (error) {
    if (answerOf(error).data?.nevoCode !== 'reservation.already-made') {
      throw error;
    }
    // Made by an earlier press whose answer was lost. When it was cancelled since, it holds nothing: a new one is made.
    if ((await getReservation(newReservationId)).status === 'Cancelled') {
      askedFor.delete(reservationId);
      return makeNew(shown);
    }
  }

  return newReservationId;
}

async function reserveAgain(shown: Reservation): Promise<ActionOutcome> {
  const { reservationId } = shown;
  const newReservationId = await makeNew(shown);

  // The former one goes only now that the new one exists, and only when nobody has touched it meanwhile.
  let oldKept = false;
  try {
    const present = await getReservation(reservationId);
    if (present.status !== 'Cancelled') {
      if (contentOf(present) === contentOf(shown)) {
        await cancelReservation({ hotelId: shown.hotelId, reservationId, version: shown.version, operationId: operationId() });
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
    if (!retry || action === 'reserveAgain') {
      const present = await getReservation(shown.reservationId);
      if (contentOf(present) !== contentOf(shown)) return { kind: 'changed', present };
    }
    const request = { hotelId: shown.hotelId, operationId, reservationId: shown.reservationId, version: shown.version };
    if (action === 'reserveAgain') {
      return await reserveAgain(shown);
    }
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
