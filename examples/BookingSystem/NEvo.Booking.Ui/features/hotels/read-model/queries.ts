import { useQuery, useQueryClient } from '@tanstack/react-query';

import { readHotels } from './api';
import type { Hotel } from './types';

export const HOTELS_KEY = ['hotels'] as const;

export const useHotels = (enabled: boolean) =>
  useQuery({ queryKey: HOTELS_KEY, queryFn: readHotels, enabled });

/** Reads the list of hotels again after a change and inspects the cached list. */
export function useAfterHotelChange() {
  const queries = useQueryClient();

  return {
    /** Whether the list could be read. */
    readAgain: () =>
      queries.refetchQueries({ queryKey: HOTELS_KEY }, { throwOnError: true }).then(
        () => true,
        () => false,
      ),
    /** The name of the hotel in the cached list, if it is there. */
    hotelNamed: (hotelId: string) =>
      queries.getQueryData<readonly Hotel[]>(HOTELS_KEY)?.find((one) => one.hotelId === hotelId)?.name,
    /** The version of the hotel in the cached list, if it is there. */
    hotelVersion: (hotelId: string) =>
      queries.getQueryData<readonly Hotel[]>(HOTELS_KEY)?.find((one) => one.hotelId === hotelId)?.version,
  };
}
