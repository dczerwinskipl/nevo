import type { ManagedHotel } from '../../shared/hotel';
import { useRooms } from '../rooms/read-model';

/** How many rooms a hotel has, those out of use included. `null`: not known; `undefined`: being read. */
export function useRoomCount(hotel: ManagedHotel): number | null | undefined {
  const rooms = useRooms(hotel.readsRooms ? hotel.hotelId : undefined);

  return !hotel.readsRooms ? null : (rooms.data?.length ?? (rooms.isError ? null : undefined));
}
