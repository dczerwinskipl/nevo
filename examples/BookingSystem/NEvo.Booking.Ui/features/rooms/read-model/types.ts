/** A free room as `/api/availability/free-rooms` answers it. */
export interface FreeRoom {
  roomId: string;
  hotelId: string;
}

/** Days of a stay, `yyyy-MM-dd`, the end not included. */
export interface Period {
  start: string;
  end: string;
}

/** A room as `/api/room-management/rooms` answers it. */
export interface Room {
  roomId: string;
  hotelId: string;
  name: string;
  capacity: number;
  status: 'Active' | 'Inactive';
  version: string;
}
