import { isForbidden } from '../../../shared/api/refusal';

export function holdRefusal(error: unknown): 'taken' | 'arrival' | 'forbidden' | 'failed' {
  if (isForbidden(error)) return 'forbidden';
  const { data } = (error ?? {}) as { data?: { nevoCode?: string } };
  switch (data?.nevoCode) {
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
