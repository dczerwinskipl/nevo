import { useQueries } from '@tanstack/react-query';
import { useEffect } from 'react';

import { useHotels } from '../features/hotels/read-model';
import { mayAnywhere, type Module, type Rights } from '../shared/rights';
import { readRights } from './api';
import { applicationState, type ApplicationState } from './applicationState';
import { useChosenHotel } from './useChosenHotel';

const MODULES: readonly Module[] = ['rooms', 'availability', 'reservations'];

/**
 * The rights, the names of the hotels and what they show. While it is `loading` nothing is decided. Rights that were
 * read once stay in use when a later reading fails.
 */
export function useApplication() {
  const answers = useQueries({
    queries: MODULES.map((module) => ({
      queryKey: ['my-rights', module],
      queryFn: () => readRights(module),
      staleTime: 0,
    })),
  });
  const rights: Rights = Object.fromEntries(
    MODULES.flatMap((module, index) => {
      const { data } = answers[index]!;

      return data ? [[module, data]] : [];
    }),
  );
  const mayReadRooms = mayAnywhere(rights, 'rooms.read') === true;
  const hotels = useHotels(mayReadRooms);
  const { preferred, isOpen, open, choose } = useChosenHotel();
  // A reading that failed is pending again while it is repeated: only the first one is waited for.
  const first = (query: { data: unknown; errorUpdateCount: number }) =>
    query.data === undefined && query.errorUpdateCount === 0;
  // Once the places are shown, names that are read only now, after rights came back, do not take the page away.
  const loading = answers.some(first) || (!isOpen && mayReadRooms && first(hotels));
  const state: ApplicationState | { kind: 'loading' } = loading
    ? { kind: 'loading' }
    : applicationState(rights, mayReadRooms ? hotels.data : undefined, ...preferred);
  const shown = state.kind === 'open';
  const hotelId = state.kind === 'open' ? state.hotel?.hotelId : undefined;
  useEffect(() => {
    if (shown) {
      open(hotelId);
    }
  }, [shown, hotelId, open]);

  return {
    state,
    rights,
    choose,
    retry: () => {
      for (const answer of answers) {
        void answer.refetch();
      }
      if (mayReadRooms) {
        void hotels.refetch();
      }
    },
  };
}
