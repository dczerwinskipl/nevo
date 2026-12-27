import { useInfiniteQuery, useQuery, type QueryClient } from '@tanstack/react-query';

import { isForbidden } from '../../../shared/api/refusal';
import { findReservations, getReservation } from './api';
import { rowsOnce } from './rows';
import { confirmByOf } from './state';
import type { Reservation, ReservationFilter, ReservationView } from './types';

const PAGE = 50;
/** The most the service gives at once. */
const WHOLE_PAGE = 100;
/** Not under a hotel: which hotel a reservation is in is known only after it was read. */
const ONE = 'reservation';

/** Everything read about the reservations of a hotel. */
export const reservationsKey = (hotelId: string | undefined) => ['reservations', hotelId] as const;

/** Reads again what is shown of the reservations of a hotel, and the reservation that is open. */
export const readAgain = (queries: QueryClient, hotelId: string | undefined) =>
  queries.invalidateQueries({
    predicate: ({ queryKey: [what, of] }) => what === ONE || (what === 'reservations' && of === hotelId),
  });

export const reservationKey = (reservationId: string) => [ONE, reservationId] as const;

/** Reads the open reservation again. Whether it could be read. */
export const readOne = (queries: QueryClient, reservationId: string) =>
  queries.refetchQueries({ queryKey: reservationKey(reservationId), exact: true }, { throwOnError: true }).then(
    () => true,
    () => false,
  );

/** Reads again the lists of a hotel: the views, the number at "Waiting" and the reservations of its rooms. */
export const readListsAgain = (queries: QueryClient, hotelId: string) =>
  queries.invalidateQueries({ queryKey: reservationsKey(hotelId) });

/** One reservation by its id. `chosenHotelId`: nothing is asked before there is a hotel. */
export function useReservation(reservationId: string, chosenHotelId: string | undefined) {
  const query = useQuery({
    queryKey: reservationKey(reservationId),
    queryFn: () => getReservation(reservationId, chosenHotelId!),
    enabled: chosenHotelId !== undefined,
  });

  return {
    reservation: isForbidden(query.error) ? undefined : query.data,
    error: query.error,
    readAt: query.dataUpdatedAt,
    retry: () => void query.refetch(),
  };
}

/** The current reservations of one room, all of them, with whether they are still loading. */
export function useRoomReservationsState(hotelId: string | undefined, roomId: string | undefined) {
  const enabled = hotelId !== undefined && roomId !== undefined;
  const query = useQuery({
    queryKey: [...reservationsKey(hotelId), 'room', roomId],
    queryFn: async () => {
      const rows: Reservation[] = [];
      for (;;) {
        const page = await findReservations({
          hotelId: hotelId!,
          view: 'Current' as const,
          roomId,
          skip: rows.length,
          take: WHOLE_PAGE,
        });
        rows.push(...page.items);
        if (rows.length >= page.total || page.items.length === 0) {
          return rows;
        }
      }
    },
    enabled,
  });

  return {
    rows: isForbidden(query.error) ? undefined : query.data,
    loading: enabled && query.isPending && !query.isError,
  };
}

/** The current reservations of one room, all of them. Missing while they are not known. */
export function useRoomReservations(hotelId: string | undefined, roomId: string | undefined) {
  return useRoomReservationsState(hotelId, roomId).rows;
}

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
