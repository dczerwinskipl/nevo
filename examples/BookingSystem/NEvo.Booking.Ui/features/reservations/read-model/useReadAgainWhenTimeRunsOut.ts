import { useQueryClient } from '@tanstack/react-query';
import { useEffect, useRef, useState } from 'react';

import { readAgain } from './queries';

/**
 * When to read, counted from the end of a countdown: at once, and a few times more, because the clock of this computer can
 * be ahead of the server's, which then still counts the time as running. After the last one a countdown is given up.
 */
const AFTER_THE_END = [0, 2_000, 10_000, 60_000];

/**
 * Reads the reservations of the hotel again when one of these countdowns reaches zero. `alsoRead`: what else depends on
 * the countdown and is read at the same moments.
 */
export function useReadAgainWhenTimeRunsOut(
  hotelId: string | undefined,
  deadlines: readonly (number | undefined)[],
  alsoRead?: () => void,
) {
  const queries = useQueryClient();
  // The last moment that was read at. It only moves on, whatever the answers are, so the next one is always planned.
  const [done, setDone] = useState(Date.now);
  const onRun = useRef(alsoRead);
  useEffect(() => {
    onRun.current = alsoRead;
  });
  const next = Math.min(
    ...deadlines
      .flatMap((end) => (end === undefined ? [] : AFTER_THE_END.map((after) => end + after)))
      .filter((moment) => moment > done),
  );

  useEffect(() => {
    if (!Number.isFinite(next)) {
      return;
    }
    const timer = setTimeout(
      () => {
        // Also what was missed while nobody looked: one reading answers all of it.
        setDone(Math.max(next, Date.now()));
        void readAgain(queries, hotelId);
        onRun.current?.();
      },
      Math.max(next - Date.now(), 0),
    );

    return () => clearTimeout(timer);
  }, [hotelId, next, queries]);
}
