import type { CalendarDate } from '@internationalized/date';
import { useContext, useEffect, useRef, useState } from 'react';
import { RangeCalendarStateContext } from 'react-aria-components';

import { choiceOf, type StayDays } from './choiceOf';

/** The arrival that waits for its departure, which the range calendar keeps to itself. */
export function useArrivalChoice() {
  const waiting = useRef<CalendarDate | null>(null);
  const dragging = useRef(false);
  const [again, setAgain] = useState<CalendarDate | null>(null);

  return {
    waiting,
    dragging,
    /** An arrival that was chosen again and has to be given back to the calendar. */
    again,
    given: () => setAgain(null),
    /** The period that two presses chose; nothing when they chose the arrival again. */
    take(range: { start: CalendarDate; end: CalendarDate }): StayDays | undefined {
      const choice = choiceOf(range, waiting.current, dragging.current);
      if ('period' in choice) {
        return choice.period;
      }
      setAgain(choice.arrival);
    },
  };
}

/** For a part inside the calendar, which alone sees its state: keeps the choice and the calendar in step. */
export function useFollowedArrival(
  { waiting, dragging, again, given }: ReturnType<typeof useArrivalChoice>,
  onPending: (arrival: CalendarDate | null) => void,
) {
  const state = useContext(RangeCalendarStateContext)!;
  const anchor = state.anchorDate as CalendarDate | null;

  // While the chosen arrival is dragged the calendar holds its departure, and no departure is being chosen.
  const movingArrival = state.isDragging && anchor !== null && state.value?.end.compare(anchor) === 0;

  useEffect(() => {
    waiting.current = anchor;
    dragging.current = state.isDragging;
    onPending(movingArrival ? null : (anchor ?? again));
  }, [anchor?.toString(), again?.toString(), state.isDragging]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => {
    if (again) {
      state.setAnchorDate(again);
      given();
    }
  }, [again]); // eslint-disable-line react-hooks/exhaustive-deps
}
