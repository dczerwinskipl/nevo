import { useInfiniteQuery, useQuery } from '@tanstack/react-query';

import { isForbidden } from '../../../shared/api/refusal';
import { findReservations } from './api';
import { rowsOnce } from './rows';
import { confirmByOf } from './state';
import type { ReservationFilter, ReservationView } from './types';

const PAGE = 50;

/** Everything read about the reservations of a hotel. */
export const reservationsKey = (hotelId: string | undefined) => ['reservations', hotelId] as const;

/** A view of the reservations of a hotel, page by page. */
export function useReservations(
  hotelId: string | undefined,
  view: ReservationView,
  filter: ReservationFilter,
  enabled: boolean,
) {
  const query = useInfiniteQuery({
    // The view and the filter are part of the key, so an answer for former ones is never shown.
    queryKey: [...reservationsKey(hotelId), 'list', view, filter.roomId, filter.start, filter.end],
    queryFn: ({ pageParam }) => findReservations({ hotelId: hotelId!, view, ...filter, skip: pageParam, take: PAGE }),
    initialPageParam: 0,
    getNextPageParam: (last, pages) => {
      const read = pages.reduce((sum, page) => sum + page.items.length, 0);

      return last.items.length && read < last.total ? read : undefined;
    },
    enabled: enabled && hotelId !== undefined,
  });

  // What may not be read any more is not shown, although it was read before.
  const data = isForbidden(query.error) ? undefined : query.data;

  return {
    rows: data && rowsOnce(data.pages),
    total: data?.pages.at(-1)?.total,
    error: query.error,
    /** The rows are those of an earlier reading: the last one failed. */
    outdated: query.isRefetchError,
    reading: query.isFetching,
    hasMore: query.hasNextPage,
    readingMore: query.isFetchingNextPage,
    moreFailed: query.isFetchNextPageError,
    more: () => void query.fetchNextPage(),
    retry: () => void query.refetch(),
  };
}

/** What waits for a confirmation, whatever the filters are: how many, and until when the most urgent one has time. */
export function useWaiting(hotelId: string | undefined) {
  const { data, error } = useQuery({
    queryKey: [...reservationsKey(hotelId), 'waiting'],
    queryFn: () => findReservations({ hotelId: hotelId!, view: 'Waiting', skip: 0, take: 1 }),
    enabled: hotelId !== undefined,
  });
  const page = isForbidden(error) ? undefined : data;
  const first = page?.items[0];

  return { total: page?.total ?? 0, confirmBy: first && confirmByOf(first) };
}
