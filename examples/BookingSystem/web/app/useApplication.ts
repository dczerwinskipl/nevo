import { useQueries } from '@tanstack/react-query';
import { useState } from 'react';

import { useHotels } from '../features/hotels/read-model';
import { mayAnywhere, type Module, type Rights } from '../shared/rights';
import { readRights } from './api';
import { applicationState, type ApplicationState } from './applicationState';

const MODULES: readonly Module[] = ['rooms', 'availability', 'reservations'];

const REMEMBERED = 'nevo-booking.hotel';

/**
 * The rights, the names of the hotels and the chosen one. While it is `loading` nothing is decided. Rights that were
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
  const [remembered, setRemembered] = useState(() => localStorage.getItem(REMEMBERED));
  // A reading that failed is pending again while it is repeated: only the first one is waited for.
  const first = (query: { data: unknown; errorUpdateCount: number }) =>
    query.data === undefined && query.errorUpdateCount === 0;
  // What the user is already working in. Names that are read only now, after rights came back, neither take the page
  // away nor move the user to another hotel.
  const [opened, setOpened] = useState<{ hotelId?: string }>();
  const loading = answers.some(first) || (!opened && mayReadRooms && first(hotels));
  const state: ApplicationState | { kind: 'loading' } = loading
    ? { kind: 'loading' }
    : applicationState(rights, mayReadRooms ? hotels.data : undefined, remembered ?? opened?.hotelId ?? null);
  if (state.kind === 'open' && (!opened || opened.hotelId !== state.hotel?.hotelId)) {
    setOpened({ hotelId: state.hotel?.hotelId });
  }

  return {
    state,
    rights,
    choose: (hotelId: string) => {
      localStorage.setItem(REMEMBERED, hotelId);
      setRemembered(hotelId);
    },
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
