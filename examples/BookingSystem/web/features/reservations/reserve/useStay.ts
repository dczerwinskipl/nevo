import { getLocalTimeZone, today } from '@internationalized/date';
import { useNavigate, useRouterState, useSearch } from '@tanstack/react-router';
import { useState } from 'react';

import { withoutSlash } from '../../../shared/panel/panel';
import { firstArrival } from '../arrivalDays';
import { stayOf, type Stay, type StaySearch } from './stayDays';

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
  const present = useSearch({ strict: false });
  const [kept, setKept] = useState(present);
  if (here && kept !== present) {
    setKept(present);
  }
  const search = here ? present : kept;

  const localToday = today(getLocalTimeZone());
  const first = firstArrival(localToday, today('UTC'));
  const stay = stayOf(search, first);

  /** Only what is given, so that a change of the people does not replace days that somebody chose. */
  const inAddress = ({ arrival, departure, people }: Partial<Stay>) => ({
    ...(arrival && { arrival: arrival.toString() }),
    ...(departure && { departure: departure.toString() }),
    ...(people !== undefined && { people }),
  });
  const go = (to: typeof CHOOSE | typeof SUMMARY, changes: StaySearch, replace = false) =>
    void navigate({
      to,
      search: (previous: object) => ({ ...previous, ...changes }),
      replace,
      resetScroll: false,
    });

  return {
    stay,
    first,
    today: localToday,
    roomId: search.stayRoom,
    onSummary: pathname === SUMMARY,
    change: (changes: Partial<Stay>) => go(CHOOSE, inAddress(changes), true),
    /**
     * The days go into the address with the room: after midnight the summary then still knows which days were meant,
     * and leads back to choose others when they have passed. Any earlier refusal on this entry ends when going on.
     */
    chooseRoom: (roomId: string) => {
      if (location.state.refusal && typeof window !== 'undefined') {
        const rest: Record<string, unknown> = { ...window.history.state };
        delete rest.refusal;
        delete rest.room;
        window.history.replaceState(rest, '', location.href);
      }
      go(SUMMARY, { ...inAddress(stay), stayRoom: roomId });
    },
    chooseAnother: () => go(CHOOSE, {}),
  };
}
