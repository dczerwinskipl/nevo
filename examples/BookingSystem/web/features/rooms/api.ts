import { madeUpRoomChange } from '../../made-up';
import { http } from '../../shared/api/http';

export interface NewRoom {
  roomId: string;
  hotelId: string;
  name: string;
  capacity: number;
}

export interface RoomUpdate {
  roomId: string;
  name: string;
  capacity: number;
}

/** Registers a room with an id chosen by the screen. */
export const registerRoom = (room: NewRoom) =>
  madeUpRoomChange({ kind: 'register', ...room }, () => http.post('/rooms', room));

/** Changes both the name and capacity of an active room. */
export const changeRoom = (room: RoomUpdate) =>
  madeUpRoomChange({ kind: 'change', ...room }, () => http.post('/rooms/change', room));

/** Takes a room out of use permanently. */
export const deactivateRoom = (roomId: string) =>
  madeUpRoomChange({ kind: 'deactivate', roomId }, () => http.post('/rooms/deactivate', { roomId }));
