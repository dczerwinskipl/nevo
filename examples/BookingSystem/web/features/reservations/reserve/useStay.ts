import { getLocalTimeZone, today } from '@internationalized/date';
import { useNavigate, useRouterState } from '@tanstack/react-router';
import { useState } from 'react';

import { withoutSlash } from '../../../shared/panel/panel';
import { firstArrival } from '../arrivalDays';
import { stayOf, type Stay } from './stayDays';

export const CHOOSE = '/reservations/new';
export const SUMMARY = '/reservations/new/summary';
export const NEW_RESERVATION_SEARCH = ['arrival', 'departure', 'people', 'stayRoom', 'sameRoom'] as const;

/**
 * The stay of the address and the ways to change it. A step that is being left, which a phone still shows for a
 * moment, keeps what it had.
 */
export function useStay() {
  const navigate = useNavigate();
  const location = useRouterState({ select: (state) => state.location });
  const pathname = withoutSlash(location.pathname);
  const here = pathname === CHOOSE || pathname === SUMMARY;
  const [kept, setKept] = useState(location.search);
  if (here && kept !== location.search) {
    setKept(location.search);
  }
  const search = (here ? location.search : kept) as { stayRoom?: unknown };

  const localToday = today(getLocalTimeZone());
  const first = firstArrival(localToday, today('UTC'));
  const stay = stayOf(search, first);

  /** Only what is given, so that a change of the people does not replace days that somebody chose. */
  const inAddress = ({ arrival, departure, people }: Partial<Stay>) => ({
    ...(arrival && { arrival: arrival.toString() }),
    ...(departure && { departure: departure.toString() }),
    ...(people !== undefined && { people }),
  });
  const go = (to: string, changes: object, replace = false) =>
    void navigate({
      to,
      search: ((previous: object) => ({ ...previous, ...changes })) as never,
      replace,
      resetScroll: false,
    });

  return {
    stay,
    first,
    today: localToday,
    roomId: typeof search.stayRoom === 'string' ? search.stayRoom : undefined,
    onSummary: pathname === SUMMARY,
    change: (changes: Partial<Stay>) => go(CHOOSE, inAddress(changes), true),
    /**
     * The days go into the address with the room: after midnight the summary then still knows which days were meant,
     * and leads back to choose others when they have passed. Any earlier refusal on this entry ends when going on.
     */
    chooseRoom: (roomId: string) => {
      if ((location.state as { refusal?: unknown }).refusal && typeof window !== 'undefined') {
        const { refusal: _, room: __, ...rest } = (window.history.state ?? {}) as Record<string, unknown>;
        window.history.replaceState(rest, '', location.href);
      }
      go(SUMMARY, { ...inAddress(stay), stayRoom: roomId });
    },
    chooseAnother: () => go(CHOOSE, {}),
  };
}
