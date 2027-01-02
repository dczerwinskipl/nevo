/** A reservation as `/api/reservations/find` answers it. Days are `yyyy-MM-dd`, the end not included. */
export interface Reservation {
  version: string;
  reservationId: string;
  hotelId: string;
  roomId: string;
  /** Missing when RoomManagement does not tell. */
  roomName: string | null;
  start: string;
  end: string;
  status: 'Pending' | 'Confirmed' | 'Cancelled';
  /** Only of a pending reservation. */
  confirmBy: string | null;
  /** New days that are held and wait for a confirmation. */
  proposal: { start: string; end: string; confirmBy: string } | null;
}

export interface ReservationPage {
  items: readonly Reservation[];
  total: number;
}

export type ReservationView = 'Current' | 'Waiting' | 'Past';

/** What narrows a view: a room, and a period with at least one night of the reservation in it. */
export interface ReservationFilter {
  roomId?: string;
  start?: string;
  end?: string;
}

export interface ReservationQuery extends ReservationFilter {
  hotelId: string;
  view: ReservationView;
  skip: number;
  take: number;
}
