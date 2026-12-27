import { http } from '../../../shared/api/http';
import type { FreeRoom, Period } from './types';

export async function readFreeRooms(hotelId: string, period: Period): Promise<FreeRoom[]> {
  const query = new URLSearchParams({ hotelId, start: period.start, end: period.end });
  const { items } = await http.get<{ items: FreeRoom[] }>(`/availability/free-rooms?${query}`);

  return items;
}
