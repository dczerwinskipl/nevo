import type { CalendarDate } from '@internationalized/date';
import { useCallback, useContext, useEffect, useRef, useState } from 'react';
import { RangeCalendarStateContext } from 'react-aria-components';

import { choiceOf, type StayDays } from './choiceOf';

/** The arrival that waits for its departure, which the range calendar keeps to itself. */
export function useArrivalChoice() {
  const waiting = useRef<CalendarDate | null>(null);
  const dragging = useRef(false);
  const [again, setAgain] = useState<CalendarDate | null>(null);

  const sync = useCallback((anchor: CalendarDate | null, isDragging: boolean) => {
    waiting.current = anchor;
    dragging.current = isDragging;
  }, []);
  const given = useCallback(() => setAgain(null), []);

  return {
    sync,
    /** An arrival that was chosen again and has to be given back to the calendar. */
    again,
    given,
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
  { sync, again, given }: ReturnType<typeof useArrivalChoice>,
  onPending: (arrival: CalendarDate | null) => void,
) {
  const state = useContext(RangeCalendarStateContext)!;
  const anchor = state.anchorDate as CalendarDate | null;
  const pendingRef = useRef(onPending);
  useEffect(() => {
    pendingRef.current = onPending;
  });

  // While the chosen arrival is dragged the calendar holds its departure, and no departure is being chosen.
  const movingArrival = state.isDragging && anchor !== null && state.value?.end.compare(anchor) === 0;
  const anchorKey = anchor?.toString();
  const againKey = again?.toString();
  const latest = useRef({ anchor, again, movingArrival });
  useEffect(() => {
    latest.current = { anchor, again, movingArrival };
  });

  useEffect(() => {
    const current = latest.current;
    sync(current.anchor, state.isDragging);
    pendingRef.current(current.movingArrival ? null : (current.anchor ?? current.again));
  }, [anchorKey, againKey, state.isDragging, sync]);

  useEffect(() => {
    if (again) {
      state.setAnchorDate(again);
      given();
    }
  }, [again, given, state]);
}
