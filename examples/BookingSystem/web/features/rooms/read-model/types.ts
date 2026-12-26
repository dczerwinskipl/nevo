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
