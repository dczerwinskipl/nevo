/** One reservation (R6). Days are `yyyy-MM-dd`, the end not included; times are ISO instants. */
export interface Reservation {
  reservationId: string;
  hotelId: string;
  roomId: string;
  /** Null when RoomManagement did not tell. */
  roomName: string | null;
  start: string;
  end: string;
  status: 'Pending' | 'Confirmed' | 'Cancelled';
  /** Only of a pending reservation. */
  confirmBy: string | null;
  proposal: { start: string; end: string; confirmBy: string } | null;
}
