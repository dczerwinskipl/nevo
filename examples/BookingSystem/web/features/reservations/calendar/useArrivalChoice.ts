import type { CalendarDate } from '@internationalized/date';
import { useContext, useEffect, useRef, useState } from 'react';
import { RangeCalendarStateContext } from 'react-aria-components';

import { choiceOf, type StayDays } from './choiceOf';

/** The arrival that waits for its departure, which the range calendar keeps to itself. */
export function useArrivalChoice() {
  const waiting = useRef<CalendarDate | null>(null);
  const [again, setAgain] = useState<CalendarDate | null>(null);

  return {
    waiting,
    /** An arrival that was chosen again and has to be given back to the calendar. */
    again,
    given: () => setAgain(null),
    /** The period that two presses chose; nothing when they chose the arrival again. */
    take(range: { start: CalendarDate; end: CalendarDate }): StayDays | undefined {
      const choice = choiceOf(range, waiting.current);
      if ('period' in choice) {
        return choice.period;
      }
      setAgain(choice.arrival);
    },
  };
}

/** For a part inside the calendar, which alone sees its state: keeps the choice and the calendar in step. */
export function useFollowedArrival(
  { waiting, again, given }: ReturnType<typeof useArrivalChoice>,
  onPending: (arrival: CalendarDate | null) => void,
) {
  const state = useContext(RangeCalendarStateContext)!;
  const anchor = state.anchorDate as CalendarDate | null;

  useEffect(() => {
    waiting.current = anchor;
    onPending(anchor ?? again);
  }, [anchor?.toString(), again?.toString()]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => {
    if (again) {
      state.setAnchorDate(again);
      given();
    }
  }, [again]); // eslint-disable-line react-hooks/exhaustive-deps
}
