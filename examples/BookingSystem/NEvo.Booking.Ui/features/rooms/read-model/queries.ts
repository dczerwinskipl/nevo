import { useQuery, useQueryClient } from '@tanstack/react-query';

import { readFreeRooms, readRooms } from './api';
import type { Period, Room } from './types';

export const roomsKey = (hotelId: string | undefined) => ['rooms', hotelId] as const;

export const useRooms = (hotelId: string | undefined) =>
  useQuery({ queryKey: roomsKey(hotelId), queryFn: () => readRooms(hotelId!), enabled: hotelId !== undefined });

/** Everything read about which rooms of a hotel are free. */
export const freeRoomsKey = (hotelId: string | undefined) => ['free-rooms', hotelId] as const;

/** The days are part of the key, so the answer for former days is never shown for the present ones. */
export const useFreeRooms = (hotelId: string | undefined, period: Period) =>
  useQuery({
    queryKey: [...freeRoomsKey(hotelId), period.start, period.end],
    queryFn: () => readFreeRooms(hotelId!, period),
    enabled: hotelId !== undefined,
  });

/** Refetches rooms after a change, invalidates free rooms, and inspects the cached room list. */
export function useAfterRoomChange() {
  const queries = useQueryClient();

  return {
    /** Whether the room list could be read. */
    readAgain: (hotelId: string) => {
      void queries.invalidateQueries({ queryKey: freeRoomsKey(hotelId) });

      return queries.refetchQueries({ queryKey: roomsKey(hotelId) }, { throwOnError: true }).then(
        () => true,
        () => false,
      );
    },
    roomOf: (hotelId: string, roomId: string) =>
      queries.getQueryData<readonly Room[]>(roomsKey(hotelId))?.find((room) => room.roomId === roomId),
    version: (hotelId: string, roomId: string) =>
      queries.getQueryData<readonly Room[]>(roomsKey(hotelId))?.find((room) => room.roomId === roomId)?.version,
  };
}
