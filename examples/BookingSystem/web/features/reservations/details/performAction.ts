import { getReservation, type Reservation } from '../read-model';
import { cancelReservation, confirmReservation, makeReservation } from '../api';

export type ReservationAction = 'confirm' | 'reserveAgain' | 'cancel';

export type ActionOutcome =
  /** `present`: what was read and shows that an earlier press did it. */
  | { kind: 'done'; newReservationId?: string; oldKept?: boolean; present?: Reservation }
  /** Somebody was there first. `present`: what was read instead of sending anything. */
  | { kind: 'changed'; present?: Reservation }
  /** No answer, or one that says nothing the user can act on. `unanswered`: it was sent, and may have been done. */
  | { kind: 'failed'; unanswered?: boolean }
  /**
   * `expired`: the time to confirm is over. `late`: the day of arrival is no longer in the future. `refused`: the room
   * is not free for a new reservation.
   */
  | { kind: 'expired' | 'late' | 'refused' | 'forbidden' };

/** As the HTTP client has it: the status of the answer, and the code in its problem document. */
const answerOf = (error: unknown) => (error ?? {}) as { status?: number; data?: { nevoCode?: string } };

const BY_CODE: Partial<Record<string, Exclude<ActionOutcome['kind'], 'done' | 'failed'>>> = {
  'hold.expired': 'expired',
  'reservation.cancelled': 'changed',
  'concurrency-conflict': 'changed',
  'room.not-available': 'refused',
  'room.unknown': 'refused',
  'reservation.period-not-in-future': 'late',
};

function outcomeOf(error: unknown): ActionOutcome {
  const { status, data } = answerOf(error);
  // An ended sign-in is not an answer about the reservation: it goes to who signs in again.
  if (status === 401) {
    throw error;
  }
  const byCode = data?.nevoCode ? BY_CODE[data.nevoCode] : undefined;

  return { kind: byCode ?? (status === 404 ? 'changed' : status === 403 ? 'forbidden' : 'failed') };
}

/** Everything an action depends on. The name of the room is not among it. */
const contentOf = ({ status, roomId, start, end, confirmBy, proposal }: Reservation) =>
  JSON.stringify([status, roomId, start, end, confirmBy, proposal?.start, proposal?.end, proposal?.confirmBy]);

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

/** The status an action leads to, when it changes the reservation itself. */
const LEADS_TO: Partial<Record<ReservationAction, Reservation['status']>> = { confirm: 'Confirmed', cancel: 'Cancelled' };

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
      return action === unanswered && present.status === LEADS_TO[action]
        ? { kind: 'done', present }
        : { kind: 'changed', present };
    }
    if (action === 'reserveAgain') {
      return await reserveAgain(shown);
    }
    sending = true;
    await (action === 'confirm' ? confirmReservation : cancelReservation)(shown.reservationId);

    return { kind: 'done' };
  } catch (error) {
    const outcome = outcomeOf(error);

    return outcome.kind === 'failed' ? { ...outcome, unanswered: sending } : outcome;
  }
}
