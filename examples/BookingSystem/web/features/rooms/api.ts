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
export const registerRoom = async (room: NewRoom): Promise<void> => {
  await http.post('/room-management/rooms', room);
};

/** Changes both the name and capacity of an active room. */
export const changeRoom = async (room: RoomUpdate): Promise<void> => {
  await http.post('/room-management/rooms/change', room);
};

/** Takes a room out of use permanently. */
export const deactivateRoom = async (roomId: string): Promise<void> => {
  await http.post('/room-management/rooms/deactivate', { roomId });
};
