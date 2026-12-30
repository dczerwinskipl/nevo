import { roomsInUse, useRooms } from '../../rooms/read-model';

/**
 * The rooms of the filter. A room of the address that the hotel does not have is no filter. When the rooms cannot be
 * read nothing can be chosen, and whether the hotel has the room is not known. A user who may not read them
 * (`offered` false) has no filter by room.
 */
export function useRoomFilter(hotelId: string | undefined, asked: string | undefined, offered: boolean) {
  const { data, isError } = useRooms(hotelId);
  const rooms = data && [...data].sort((one, other) => one.name.localeCompare(other.name, 'pl', { numeric: true }));
  const unreadable = isError && !data;

  return {
    rooms: rooms ?? [],
    unreadable,
    /** The room that filters the list. */
    roomId: unreadable || rooms?.some((room) => room.roomId === asked) ? asked : undefined,
    /** Before this is known the list is not asked for, so that it is not shown for a room of another hotel. */
    known: !offered || asked === undefined || data !== undefined || isError,
    noRoomInUse: data !== undefined && roomsInUse(data).length === 0,
  };
}
