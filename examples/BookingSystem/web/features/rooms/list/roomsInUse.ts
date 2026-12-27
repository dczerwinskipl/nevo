import type { Room } from '../read-model';

/** The rooms that can be reserved, in the order people count: A 101 before A 1000. */
export const roomsInUse = (rooms: readonly Room[]) =>
  rooms
    .filter((room) => room.status !== 'Inactive')
    .sort((one, other) => one.name.localeCompare(other.name, 'pl', { numeric: true }));
