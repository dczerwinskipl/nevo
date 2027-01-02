import { roomsInUse, type Room } from '../read-model';

export type RoomsView = 'active' | 'inactive';

/** Rooms for the chosen tab, in the order people count (A 101 before A 1000), filtered by name. */
export function roomRows(rooms: readonly Room[], view: RoomsView, query: string): Room[] {
  const ordered =
    view === 'inactive'
      ? rooms
          .filter((room) => room.status === 'Inactive')
          .sort((one, other) => one.name.localeCompare(other.name, 'pl', { numeric: true }))
      : roomsInUse(rooms);
  const filter = query.trim().toLowerCase();

  return filter ? ordered.filter((room) => room.name.toLowerCase().includes(filter)) : ordered;
}
