import { madeUpFreeRooms, madeUpRooms } from '../../../made-up';
import { http } from '../../../shared/api/http';
import { readAll } from '../../../shared/api/pages';
import type { FreeRoom, Period, Room } from './types';

export const readFreeRooms = (hotelId: string, period: Period): Promise<readonly FreeRoom[]> =>
  madeUpFreeRooms(
    hotelId,
    async () => {
      const query = new URLSearchParams({ hotelId, start: period.start, end: period.end });
      const { items } = await http.get<{ items: FreeRoom[] }>(`/availability/free-rooms?${query}`);

      return items;
    },
    period,
  );

/** All rooms of a hotel, those out of use included. */
export const readRooms = (hotelId: string): Promise<readonly Room[]> =>
  madeUpRooms(hotelId, () => readAll<Room>(`/rooms?${new URLSearchParams({ hotelId })}`));
