import type { Answer } from '../../shared/api/answer';
import type { Reservation } from './read-model';

export type ActionOutcome =
  /** `present`: a reading after the write. `repeatedAs`: the version an unfinished one was answered with. */
  | { kind: 'done'; newReservationId?: string; present?: Reservation; repeatedAs?: string | null }
  /** Somebody was there first. `present`: what was read instead of sending anything. */
  | { kind: 'changed'; present?: Reservation }
  /** No answer, or one that says nothing the user can act on. */
  | { kind: 'failed' }
  /**
   * `expired`: the time to confirm is over. `late`: the day of arrival is no longer in the future. `refused`: the room
   * is not free for a new reservation or new dates.
   */
  | { kind: 'expired' | 'late' | 'refused' | 'forbidden' };

const BY_CODE: Partial<Record<string, Exclude<ActionOutcome['kind'], 'done' | 'failed'>>> = {
  'hold.expired': 'expired',
  'reservation.cancelled': 'changed',
  'reservation.not-waiting': 'changed',
  'room.not-available': 'refused',
  'room.unknown': 'refused',
  'reservation.period-not-in-future': 'late',
};

/** What an answer means for an action on a reservation. */
export function outcomeOf(answer: Answer): ActionOutcome {
  switch (answer.kind) {
    case 'done':
    case 'forbidden':
      return { kind: answer.kind };
    case 'conflict':
    case 'gone':
      return { kind: 'changed' };
    case 'refused':
      return { kind: BY_CODE[answer.code] ?? 'failed' };
    default:
      return { kind: 'failed' };
  }
}

/** The same for what was sent: a repetition that is done says which version it made. */
export function outcomeOfSent({ answer, repeated }: { answer: Answer; repeated: boolean }): ActionOutcome {
  return answer.kind === 'done' && repeated ? { kind: 'done', repeatedAs: answer.version } : outcomeOf(answer);
}

/** Everything an action depends on. The name of the room is not among it. */
export const contentOf = ({ version, status, roomId, start, end, confirmBy, proposal }: Reservation) =>
  JSON.stringify([version, status, roomId, start, end, confirmBy, proposal?.start, proposal?.end, proposal?.confirmBy]);
