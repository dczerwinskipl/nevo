import { useQuery } from '@tanstack/react-query';

import { readHotels } from './api';

export const HOTELS_KEY = ['hotels'] as const;

export const useHotels = (enabled: boolean) =>
  useQuery({ queryKey: HOTELS_KEY, queryFn: readHotels, enabled });
