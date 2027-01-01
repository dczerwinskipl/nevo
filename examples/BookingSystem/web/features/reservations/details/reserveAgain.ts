import { operationId, reserveReservationAgain, type ReserveAgain } from '../api';
import type { Reservation } from '../read-model';
import { answerOf } from '../writeOutcome';

/**
 * The commands that have no answer yet, by the former reservation. They outlive the panel, so that pressing again sends the
 * same command and the server does it once. A reload loses them. The version of the former reservation still keeps a new
 * command from making a second reservation. Recovery after a reload comes with `stay-ui`.
 */
const unanswered = new Map<string, ReserveAgain>();

/** "Reserve again": one command. Answers the id of the new reservation. */
export async function reserveAgain({ hotelId, reservationId, version }: Reservation): Promise<string> {
  const kept = unanswered.get(reservationId);
  const command =
    kept?.version === version
      ? kept
      : { hotelId, reservationId, newReservationId: crypto.randomUUID(), version, operationId: operationId() };
  unanswered.set(reservationId, command);
  try {
    await reserveReservationAgain(command);
  } catch (error) {
    // A refusal is the end of this command. After no answer, or a server error, it may have been done.
    const { status } = answerOf(error);
    if (status && status < 500) {
      unanswered.delete(reservationId);
    }
    throw error;
  }
  unanswered.delete(reservationId);

  return command.newReservationId;
}
