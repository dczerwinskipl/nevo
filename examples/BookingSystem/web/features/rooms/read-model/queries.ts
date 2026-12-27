import { useQuery } from '@tanstack/react-query';

import { readRooms } from './api';

export const useRooms = (hotelId: string | undefined) =>
  useQuery({ queryKey: ['rooms', hotelId], queryFn: () => readRooms(hotelId!), enabled: hotelId !== undefined });
