import { http } from '../../../shared/api/http';
import { readAll } from '../../../shared/api/pages';
import type { FreeRoom, Period, Room } from './types';

export async function readFreeRooms(hotelId: string, period: Period): Promise<FreeRoom[]> {
  const query = new URLSearchParams({ hotelId, start: period.start, end: period.end });
  const { items } = await http.get<{ items: FreeRoom[] }>(`/availability/free-rooms?${query}`);

  return items;
}

/** All rooms of a hotel, those out of use included. */
export const readRooms = (hotelId: string) => readAll<Room>(`/rooms?${new URLSearchParams({ hotelId })}`);
