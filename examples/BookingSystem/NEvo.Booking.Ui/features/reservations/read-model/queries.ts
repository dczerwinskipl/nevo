import { useInfiniteQuery, useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query';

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
    queryFn: () => getReservation(reservationId),
    enabled: chosenHotelId !== undefined,
  });

  return {
    reservation: query.data,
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
    rows: query.data,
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

  const { data } = query;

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
  const { data } = useQuery({
    queryKey: [...reservationsKey(hotelId), 'waiting'],
    queryFn: () => findReservations({ hotelId: hotelId!, view: 'Waiting', skip: 0, take: 1 }),
    enabled: hotelId !== undefined,
  });
  const first = data?.items[0];

  return { total: data?.total ?? 0, confirmBy: first && confirmByOf(first) };
}

/**
 * Refetches one reservation and its hotel's lists after a change, and inspects the cached reservation.
 * Operations call this instead of knowing query keys directly.
 */
export function useAfterReservationChange() {
  const queries = useQueryClient();

  return {
    /** Refetches the reservation by id; returns whether it could be read. */
    readOne: (reservationId: string) => readOne(queries, reservationId),
    /** Invalidates the lists, waiting count and room stays of a hotel. */
    readLists: (hotelId: string) => readListsAgain(queries, hotelId),
    /** Invalidates the open reservation and the lists of a hotel. */
    readAll: (hotelId: string | undefined) => readAgain(queries, hotelId),
    /** The version of the cached reservation, when it is in the cache. */
    version: (reservationId: string) => queries.getQueryData<Reservation>(reservationKey(reservationId))?.version,
    /** When the cached reservation was last updated (0 when missing). */
    updatedAt: (reservationId: string) => queries.getQueryState(reservationKey(reservationId))?.dataUpdatedAt ?? 0,
  };
}
