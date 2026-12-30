import { useSlow } from '../../../shared/useSlow';
import { isForbidden } from '../../../shared/api/refusal';
import { roomsInUse, useFreeRooms, useRooms } from '../../rooms/read-model';
import { offeredRooms } from './offeredRooms';
import type { Stay } from './stayDays';

/** The rooms offered for a stay, put together from the rooms of the hotel and the free ones. Both must answer. */
export function useOfferedRooms(hotelId: string | undefined, stay: Stay) {
  const rooms = useRooms(hotelId);
  const free = useFreeRooms(hotelId, { start: stay.arrival.toString(), end: stay.departure.toString() });
  const failed = (rooms.isError && !rooms.data) || free.isError;
  const loading = !failed && !(rooms.data && free.data);

  return {
    known: rooms.data,
    failed,
    forbidden: isForbidden(free.error) || (!rooms.data && isForbidden(rooms.error)),
    loading,
    noRoom: rooms.data !== undefined && roomsInUse(rooms.data).length === 0,
    slow: useSlow(loading),
    offered: rooms.data && free.data && !failed ? offeredRooms(rooms.data, free.data, stay.people) : undefined,
    retry: () => {
      void rooms.refetch();
      void free.refetch();
    },
  };
}
