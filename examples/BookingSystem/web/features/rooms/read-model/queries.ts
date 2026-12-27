import { useQuery } from '@tanstack/react-query';

import { readFreeRooms, readRooms } from './api';
import type { Period } from './types';

export const useRooms = (hotelId: string | undefined) =>
  useQuery({ queryKey: ['rooms', hotelId], queryFn: () => readRooms(hotelId!), enabled: hotelId !== undefined });

/** The days are part of the key, so the answer for former days is never shown for the present ones. */
export const useFreeRooms = (hotelId: string | undefined, period: Period) =>
  useQuery({
    queryKey: ['free-rooms', hotelId, period.start, period.end],
    queryFn: () => readFreeRooms(hotelId!, period),
    enabled: hotelId !== undefined,
  });
