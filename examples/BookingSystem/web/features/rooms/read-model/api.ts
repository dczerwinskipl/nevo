import { http } from '../../../shared/api/http';
import { madeUpReservations } from '../../../made-up';
import { withoutHeld } from './freeRooms';
import type { FreeRoom, Period } from './types';

/**
 * The free rooms of a hotel: the real answer, without the rooms that a made-up reservation holds. The two kinds of
 * data meet only here; `connect-reservations` removes the made-up half.
 */
export async function readFreeRooms(hotelId: string, period: Period): Promise<FreeRoom[]> {
  const query = new URLSearchParams({ hotelId, start: period.start, end: period.end });
  const [{ items }, reservations] = await Promise.all([
    http.get<{ items: FreeRoom[] }>(`/availability/free-rooms?${query}`),
    madeUpReservations(),
  ]);

  return withoutHeld(items, reservations, period, new Date());
}
