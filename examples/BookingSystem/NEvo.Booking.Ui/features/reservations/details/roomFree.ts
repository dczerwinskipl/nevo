import type { RoomFree } from './panelState';

/** How long after the end of a hold Availability may still keep it. */
const HOLD_ENDS_WITHIN = 1500;

export interface RoomAnswer {
  /** A new reservation of the room was just refused. */
  refused: boolean;
  mayCheck: boolean;
  /** The free rooms could not be read. */
  failed: boolean;
  outOfUse: boolean;
  /** Whether the room is among the free ones. Missing while they are not read. */
  listed: boolean | undefined;
  /** When the free rooms were read. */
  readAt: number;
  /** When the hold of the reservation ended: the end of its countdown, or when the server said that it is over. */
  holdEndedAt: number;
}

export function roomFreeOf({ refused, mayCheck, failed, outOfUse, listed, readAt, holdEndedAt }: RoomAnswer): RoomFree {
  // Somebody was faster: until the reading says so, the room is not the free one it was.
  if (refused) {
    return 'no';
  }
  if (!mayCheck || failed) {
    return 'unknown';
  }
  if (listed === undefined) {
    return 'checking';
  }
  if (outOfUse) {
    return 'no';
  }
  if (listed) {
    return 'yes';
  }

  // Availability ends its hold a moment after the time here: an answer of before that can still have the room as taken.
  return readAt < holdEndedAt + HOLD_ENDS_WITHIN ? 'checking' : 'no';
}
