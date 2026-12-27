import { roomsInUse, type FreeRoom, type Room } from '../../rooms/read-model';

/**
 * The free rooms by name, without those that are out of use or unknown in the list of rooms. Those large enough come
 * smallest first; those too small come largest first, the nearest to fitting.
 */
export function offeredRooms(rooms: readonly Room[], free: readonly FreeRoom[], people: number) {
  const ids = new Set(free.map((room) => room.roomId));
  const offered = roomsInUse(rooms).filter((room) => ids.has(room.roomId));

  return {
    total: offered.length,
    fitting: offered.filter((room) => room.capacity >= people).sort((one, other) => one.capacity - other.capacity),
    tooSmall: offered.filter((room) => room.capacity < people).sort((one, other) => other.capacity - one.capacity),
  };
}
