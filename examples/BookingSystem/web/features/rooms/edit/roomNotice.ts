import type { Room } from '../read-model';
import type { RoomActionFailure } from './useRoomChange';

/**
 * What the panel of a room says above its buttons. `compare`: the present values are shown beside what was typed, and
 * the typed ones can be dropped.
 */
export type RoomNotice =
  /** Somebody else took it out of use. */
  | { kind: 'inactive'; compare: true }
  | { kind: 'changed' | 'added'; action: 'save' | 'take'; compare: true }
  | { kind: 'failure'; failure: RoomActionFailure; compare: boolean }
  | { kind: 'none'; compare: boolean };

export function roomNoticeOf({
  status,
  takenHere,
  failure,
  reviewing,
  added,
  busy,
}: {
  status: Room['status'];
  /** The user took the room out of use from this panel. */
  takenHere: boolean;
  /** Why the last action did not happen. */
  failure?: RoomActionFailure;
  /** Somebody else changed the room, and nothing has settled that yet. A later failure does not. */
  reviewing: boolean;
  /** The room was added already, and nothing has settled that yet. */
  added: boolean;
  busy: boolean;
}): RoomNotice {
  // Said by a refusal, or by a later reading of the rooms.
  if (failure?.kind === 'inactive' || (status === 'Inactive' && !takenHere)) {
    return { kind: 'inactive', compare: true };
  }
  const review = reviewing ? 'changed' : added ? 'added' : undefined;
  const compare = review !== undefined && failure?.kind !== 'gone';
  if (failure) {
    return failure.kind === 'changed' && review
      ? { kind: 'changed', action: failure.action, compare: true }
      : { kind: 'failure', failure, compare };
  }

  return review && !busy ? { kind: review, action: 'save', compare: true } : { kind: 'none', compare };
}
