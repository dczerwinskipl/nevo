import { http } from '../../shared/api/http';

export interface NewRoom {
  operationId: string;
  roomId: string;
  hotelId: string;
  name: string;
  capacity: number;
}

export interface RoomUpdate {
  operationId: string;
  version: string;
  hotelId: string;
  roomId: string;
  name: string;
  capacity: number;
}

export interface RoomDeactivation {
  operationId: string;
  version: string;
  hotelId: string;
  roomId: string;
}

/** Registers a room with an id chosen by the screen. */
export const registerRoom = (room: NewRoom) => http.post('/room-management/rooms', room);

/** Changes both the name and capacity of an active room. */
export const changeRoom = (room: RoomUpdate) => http.post('/room-management/rooms/change', room);

/** Takes a room out of use permanently. */
export const deactivateRoom = (room: RoomDeactivation) => http.post('/room-management/rooms/deactivate', room);
