import { expect, it } from 'vitest';

import type { Room } from '../../rooms/read-model';
import { offeredRooms, withSameRoom } from './offeredRooms';

const room = (roomId: string, name: string, capacity: number, status: Room['status'] = 'Active'): Room => ({
  roomId,
  hotelId: 'hotel',
  name,
  capacity,
  status,
  version: `v-${roomId}`,
});

const free = (...ids: string[]) => ids.map((roomId) => ({ roomId, hotelId: 'hotel' }));
const names = (rooms: readonly Room[]) => rooms.map((one) => one.name);

it('puts the smallest that fits first, then by name as people count', () => {
  const rooms = [room('1', 'A 1000', 2), room('2', 'B 1', 4), room('3', 'A 101', 2), room('4', 'A 5', 3)];

  expect(names(offeredRooms(rooms, free('1', '2', '3', '4'), 2).fitting)).toEqual(['A 101', 'A 1000', 'A 5', 'B 1']);
});

it('keeps those too small apart, the nearest to fitting first', () => {
  const rooms = [room('1', 'A 1', 1), room('2', 'A 2', 3), room('3', 'A 3', 2), room('4', 'A 4', 5)];
  const offered = offeredRooms(rooms, free('1', '2', '3', '4'), 4);

  expect(names(offered.fitting)).toEqual(['A 4']);
  expect(names(offered.tooSmall)).toEqual(['A 2', 'A 3', 'A 1']);
  expect(offered.total).toBe(4);
});

it('leaves out a room that is not free, out of use or unknown in the list', () => {
  const rooms = [room('1', 'A 1', 2), room('2', 'A 2', 2), room('3', 'A 3', 2, 'Inactive')];
  const offered = offeredRooms(rooms, free('1', '3', 'unknown'), 2);

  expect(names(offered.fitting)).toEqual(['A 1']);
  expect(offered.total).toBe(1);
});

it('keeps both of two rooms with the same name', () => {
  const rooms = [room('1', 'A 1', 2), room('2', 'A 1', 2)];

  expect(offeredRooms(rooms, free('1', '2'), 2).fitting.map((one) => one.roomId)).toEqual(['1', '2']);
});

it('separates the same room when free, marks it unavailable when taken, and omits a room of another hotel', () => {
  const rooms = [room('1', 'A 101', 2), room('2', 'A 102', 4)];

  const whenFree = withSameRoom(rooms, offeredRooms(rooms, free('1', '2'), 2), '1');
  expect(whenFree.same?.roomId).toBe('1');
  expect(whenFree.available?.roomId).toBe('1');
  expect(names(whenFree.others.fitting)).toEqual(['A 102']);
  expect(whenFree.others.total).toBe(1);

  const whenTaken = withSameRoom(rooms, offeredRooms(rooms, free('2'), 2), '1');
  expect(whenTaken.same?.roomId).toBe('1');
  expect(whenTaken.available).toBeUndefined();
  expect(names(whenTaken.others.fitting)).toEqual(['A 102']);

  const ofOtherHotel = withSameRoom(rooms, offeredRooms(rooms, free('1', '2'), 2), 'other-hotel-room');
  expect(ofOtherHotel.same).toBeUndefined();
  expect(ofOtherHotel.available).toBeUndefined();
  expect(ofOtherHotel.others.total).toBe(2);
});
