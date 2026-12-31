import type { Failure } from './hotelRefusal';

/** Why the present name is shown beside what was typed. */
export type HotelReview = 'changed' | 'named';

/**
 * What the panel of a hotel says above its buttons. `compare`: the present name is shown beside what was typed, and the
 * typed name can be dropped.
 */
export type HotelNotice =
  | { kind: 'gone' }
  | { kind: HotelReview | 'added'; action: 'save' | 'delete'; compare: true }
  | { kind: 'failure'; failure: Failure; compare: boolean }
  | { kind: 'none'; compare: boolean };

export function hotelNoticeOf({
  listed,
  present,
  failure,
  reviewing,
  added,
  busy,
}: {
  /** False for a hotel that left the list. */
  listed: boolean;
  /** The name the hotel has now. */
  present?: string;
  /** Why the last action did not happen. */
  failure?: Failure;
  /** Somebody else changed or named the hotel, and nothing has settled that yet. A later failure does not. */
  reviewing?: HotelReview;
  /** The hotel was added already, and nothing has settled that yet. */
  added: boolean;
  busy: boolean;
}): HotelNotice {
  if (!listed || failure?.kind === 'gone') {
    return { kind: 'gone' };
  }
  // A hotel without a name has nothing to compare with.
  const review = present === undefined ? undefined : (reviewing ?? (added ? 'added' : undefined));
  const compare = review !== undefined;
  if (failure) {
    const isReview = compare && (failure.kind === 'changed' || failure.kind === 'named');

    return isReview
      ? { kind: failure.kind as HotelReview, action: failure.action === 'delete' ? 'delete' : 'save', compare }
      : { kind: 'failure', failure, compare };
  }

  return review && !busy ? { kind: review, action: 'save', compare: true } : { kind: 'none', compare };
}
