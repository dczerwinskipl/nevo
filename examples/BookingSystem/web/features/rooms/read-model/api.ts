import { madeUpFreeRooms, madeUpRooms } from '../../../made-up';
import { http } from '../../../shared/api/http';
import { readAll } from '../../../shared/api/pages';
import type { FreeRoom, Period, Room } from './types';

export const readFreeRooms = (hotelId: string, period: Period): Promise<readonly FreeRoom[]> =>
  madeUpFreeRooms(hotelId, async () => {
    const query = new URLSearchParams({ hotelId, start: period.start, end: period.end });
    const { items } = await http.get<{ items: FreeRoom[] }>(`/availability/free-rooms?${query}`);

    return items;
  });

/** All rooms of a hotel, those out of use included. */
export const readRooms = (hotelId: string): Promise<readonly Room[]> =>
  madeUpRooms(hotelId, () => readAll<Room>(`/rooms?${new URLSearchParams({ hotelId })}`));

/** The right to read was taken away meanwhile. */
export const isForbidden = (error: unknown) => (error as { status?: number } | null)?.status === 403;
