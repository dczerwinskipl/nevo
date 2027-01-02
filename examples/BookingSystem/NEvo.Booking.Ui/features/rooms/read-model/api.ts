import { http } from '../../../shared/api/http';
import { readAll } from '../../../shared/api/pages';
import type { FreeRoom, Period, Room } from './types';

export const readFreeRooms = async (hotelId: string, period: Period): Promise<readonly FreeRoom[]> => {
  const query = new URLSearchParams({ hotelId, start: period.start, end: period.end });
  const { items } = await http.get<{ items: FreeRoom[] }>(`/availability/free-rooms?${query}`);

  return items;
};

/** All rooms of a hotel, those out of use included. */
export const readRooms = (hotelId: string): Promise<readonly Room[]> =>
  readAll<Room>(`/room-management/rooms?${new URLSearchParams({ hotelId })}`);
