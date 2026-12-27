import { madeUpReservations } from '../../../made-up';
import { http } from '../../../shared/api/http';
import type { ReservationPage, ReservationQuery } from './types';

/** The reservations of a hotel for a place on the screen (R5). */
export const findReservations = (query: ReservationQuery): Promise<ReservationPage> =>
  madeUpReservations(query, () => {
    const { hotelId, view, roomId, start, end, skip, take } = query;
    const parameters = new URLSearchParams({ hotelId, view, skip: String(skip), take: String(take) });
    for (const [name, value] of Object.entries({ roomId, start, end })) {
      if (value) {
        parameters.set(name, value);
      }
    }

    return http.get<ReservationPage>(`/reservations/find?${parameters}`);
  });

/** The right to read was taken away meanwhile. */
export const isForbidden = (error: unknown) => (error as { status?: number } | null)?.status === 403;
