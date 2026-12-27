import { useQueryClient } from '@tanstack/react-query';
import { useEffect } from 'react';

import { reservationsKey } from './queries';

/** Reads the reservations of the hotel again at the moment the first of these countdowns reaches zero. */
export function useReadAgainWhenTimeRunsOut(hotelId: string | undefined, deadlines: readonly (number | undefined)[]) {
  const queries = useQueryClient();
  const next = Math.min(...deadlines.filter((one): one is number => one !== undefined && one > Date.now()));

  useEffect(() => {
    if (!Number.isFinite(next)) {
      return;
    }
    const timer = setTimeout(
      () => void queries.invalidateQueries({ queryKey: reservationsKey(hotelId) }),
      next - Date.now(),
    );

    return () => clearTimeout(timer);
  }, [hotelId, next, queries]);
}
