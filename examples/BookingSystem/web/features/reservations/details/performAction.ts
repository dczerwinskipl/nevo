import { getReservation, type Reservation } from '../read-model';
import { cancelReservation, confirmReservation, makeReservation } from '../api';

export type ReservationAction = 'confirm' | 'reserveAgain' | 'cancel';

export type ActionOutcome =
  | { kind: 'done'; newReservationId?: string; oldKept?: boolean }
  /** Somebody was there first. `present`: what was read instead of sending anything. */
  | { kind: 'changed'; present?: Reservation }
  /**
   * `expired`: the time to confirm is over. `late`: the day of arrival is no longer in the future. `refused`: the room
   * is not free for a new reservation. `failed`: no answer, or one that says nothing the user can act on.
   */
  | { kind: 'expired' | 'late' | 'refused' | 'forbidden' | 'failed' };

/** As the HTTP client has it: the status of the answer, and the code in its problem document. */
const answerOf = (error: unknown) => (error ?? {}) as { status?: number; data?: { nevoCode?: string } };

const BY_CODE: Partial<Record<string, Exclude<ActionOutcome['kind'], 'done'>>> = {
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

async function reserveAgain(shown: Reservation): Promise<ActionOutcome> {
  const { reservationId, hotelId, roomId, start, end } = shown;
  const newReservationId = askedFor.get(reservationId) ?? crypto.randomUUID();
  askedFor.set(reservationId, newReservationId);
  try {
    await makeReservation({ reservationId: newReservationId, hotelId, roomId, start, end });
  } catch (error) {
    // Made by an earlier press whose answer was lost.
    if (answerOf(error).data?.nevoCode !== 'reservation.already-made') {
      return outcomeOf(error);
    }
  }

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

/**
 * One action on a reservation as it is on the screen: the present state is read first, and when it is another one,
 * nothing is sent.
 */
export async function performAction(action: ReservationAction, shown: Reservation): Promise<ActionOutcome> {
  try {
    const present = await getReservation(shown.reservationId, shown.hotelId);
    if (contentOf(present) !== contentOf(shown)) {
      return { kind: 'changed', present };
    }
    if (action === 'reserveAgain') {
      return await reserveAgain(shown);
    }
    await (action === 'confirm' ? confirmReservation : cancelReservation)(shown.reservationId);

    return { kind: 'done' };
  } catch (error) {
    return outcomeOf(error);
  }
}
