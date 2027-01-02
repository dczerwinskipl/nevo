import type { Answer } from '../../shared/api/answer';

export type ReservationOutcome = 'done' | 'changed' | 'expired' | 'late' | 'refused' | 'forbidden' | 'failed';

const BY_CODE: Partial<Record<string, Exclude<ReservationOutcome, 'done' | 'failed'>>> = {
  'hold.expired': 'expired',
  'reservation.cancelled': 'changed',
  'reservation.not-waiting': 'changed',
  'room.not-available': 'refused',
  'room.unknown': 'refused',
  'room.inactive': 'refused',
  'reservation.period-not-in-future': 'late',
};

/** What an answer of the backend means for an action on a reservation. */
export function refusalOf(answer: Answer): ReservationOutcome {
  switch (answer.kind) {
    case 'done':
    case 'forbidden':
      return answer.kind;
    case 'conflict':
    case 'gone':
      return 'changed';
    case 'refused':
      return BY_CODE[answer.code] ?? 'failed';
    default:
      return 'failed';
  }
}
