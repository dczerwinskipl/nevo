import { isForbidden } from '../../../shared/api/refusal';

/** Repeating a write whose answer was lost can tell us that the first press made the hold. */
export function holdRefusal(error: unknown): 'held' | 'taken' | 'arrival' | 'forbidden' | 'failed' {
  if (isForbidden(error)) return 'forbidden';
  const { data } = (error ?? {}) as { data?: { nevoCode?: string } };
  switch (data?.nevoCode) {
    case 'reservation.already-made':
      return 'held';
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
