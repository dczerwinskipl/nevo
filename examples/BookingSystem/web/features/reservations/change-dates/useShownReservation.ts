import { useQueryClient } from '@tanstack/react-query';
import { useCallback, useEffect, useState } from 'react';

import { freeRoomsKey } from '../../rooms/read-model';
import { confirmByOf, readListsAgain, useReadAgainWhenTimeRunsOut, type Reservation } from '../read-model';
import { contentOf } from '../writeOutcome';

/**
 * The reservation as "Change dates" shows it, and whether somebody else changed it since the step was opened (N6). After a
 * change, and when a countdown ends, what says whether the chosen days fit is read again. It stays as the user has seen
 * it while `held`, and while the difference is what the user did themselves (`isOwn`). `onFollow`: what was said about
 * the former state goes.
 */
export function useShownReservation(
  row: Reservation,
  {
    held,
    isOwn,
    onFollow,
    changedBefore = false,
  }: {
    held: boolean;
    isOwn: (shown: Reservation) => boolean;
    onFollow: () => void;
    /** It was changed since the days that are still chosen were chosen. */
    changedBefore?: boolean;
  },
) {
  const queries = useQueryClient();
  const [seen, setSeen] = useState({ reservation: row, changed: changedBefore });
  const own = isOwn(seen.reservation);
  if (!held && !own && contentOf(row) !== contentOf(seen.reservation)) {
    setSeen({ reservation: row, changed: true });
    onFollow();
  }

  const { hotelId } = row;
  const checkAgain = useCallback(() => {
    void queries.invalidateQueries({ queryKey: freeRoomsKey(hotelId) });
  }, [queries, hotelId]);
  useEffect(() => {
    if (seen.changed) {
      void readListsAgain(queries, hotelId);
      checkAgain();
    }
  }, [seen, queries, hotelId, checkAgain]);
  useReadAgainWhenTimeRunsOut(hotelId, [confirmByOf(seen.reservation)], checkAgain);

  return {
    shown: seen.reservation,
    changed: seen.changed,
    own,
    /** A refusal says that it was changed, also when the reading shows nothing new. */
    markChanged: useCallback(() => setSeen((known) => ({ ...known, changed: true })), []),
  };
}
