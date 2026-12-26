import { useQuery } from '@tanstack/react-query';

import { readHotels } from './api';

export const useHotels = (enabled: boolean) =>
  useQuery({ queryKey: ['hotels'], queryFn: readHotels, enabled });
