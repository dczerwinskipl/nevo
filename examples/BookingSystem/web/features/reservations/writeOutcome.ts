import type { Reservation } from './read-model';

export type ActionOutcome =
  /** `present`: a reading after the write. */
  | { kind: 'done'; newReservationId?: string; present?: Reservation }
  /** Somebody was there first. `present`: what was read instead of sending anything. */
  | { kind: 'changed'; present?: Reservation }
  /** No answer, or one that says nothing the user can act on. `unanswered`: it was sent, and may have been done. */
  | { kind: 'failed'; unanswered?: boolean }
  /**
   * `expired`: the time to confirm is over. `late`: the day of arrival is no longer in the future. `refused`: the room
   * is not free for a new reservation or new dates.
   */
  | { kind: 'expired' | 'late' | 'refused' | 'forbidden' };

/** As the HTTP client has it: the status of the answer, and the code in its problem document. */
export const answerOf = (error: unknown) => (error ?? {}) as { status?: number; data?: { nevoCode?: string } };

const BY_CODE: Partial<Record<string, Exclude<ActionOutcome['kind'], 'done' | 'failed'>>> = {
  'hold.expired': 'expired',
  'reservation.cancelled': 'changed',
  'reservation.not-waiting': 'changed',
  'concurrency-conflict': 'changed',
  'room.not-available': 'refused',
  'room.unknown': 'refused',
  'reservation.period-not-in-future': 'late',
};

export function outcomeOf(error: unknown): ActionOutcome {
  const { status, data } = answerOf(error);
  // An ended sign-in is not an answer about the reservation: it goes to who signs in again.
  if (status === 401) {
    throw error;
  }
  const byCode = data?.nevoCode ? BY_CODE[data.nevoCode] : undefined;

  return { kind: byCode ?? (status === 404 ? 'changed' : status === 403 ? 'forbidden' : 'failed') };
}

/** Everything an action depends on. The name of the room is not among it. */
export const contentOf = ({ version, status, roomId, start, end, confirmBy, proposal }: Reservation) =>
  JSON.stringify([version, status, roomId, start, end, confirmBy, proposal?.start, proposal?.end, proposal?.confirmBy]);
