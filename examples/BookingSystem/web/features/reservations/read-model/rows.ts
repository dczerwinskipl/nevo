import type { Reservation, ReservationPage } from './types';

/** The rows of the pages in the order of the answers. A list that moved between two pages brings a row twice. */
export const rowsOnce = (pages: readonly ReservationPage[]): Reservation[] => [
  ...new Map(pages.flatMap((page) => page.items).map((row) => [row.reservationId, row])).values(),
];
