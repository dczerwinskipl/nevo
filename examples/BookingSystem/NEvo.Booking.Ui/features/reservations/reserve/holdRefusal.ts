import type { Answer } from '../../../shared/api/answer';

export function holdRefusal(answer: Exclude<Answer, { kind: 'done' }>): 'taken' | 'arrival' | 'forbidden' | 'failed' {
  if (answer.kind === 'forbidden') return 'forbidden';
  switch (answer.kind === 'refused' ? answer.code : undefined) {
    case 'room.not-available':
    case 'room.unknown':
    case 'room.inactive':
      return 'taken';
    case 'reservation.period-not-in-future':
      return 'arrival';
    default:
      return 'failed';
  }
}
