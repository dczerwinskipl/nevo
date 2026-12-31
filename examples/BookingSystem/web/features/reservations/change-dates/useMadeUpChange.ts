import { useEffect, useRef, useState } from 'react';

import { MADE_UP_ANSWER_MS, madeUpDates, madeUpReservation } from '../../../shared/made-up';
import type { Reservation } from '../read-model';

/**
 * Somebody else changes the reservation while new dates are chosen. MADE-UP: the change comes from `shared/made-up` and
 * nothing is sent; the Task that connects reservations takes it from the reading of the reservation. The first press
 * finds the change, and the next one, the confirmation, goes back to the reservation.
 */
export function useMadeUpChange(row: Reservation, leave: () => void) {
  const [asked] = useState(madeUpDates);
  const [changed, setChanged] = useState(() =>
    asked?.atOpen ? madeUpReservation(asked.scenario, row) : undefined,
  );
  const [busy, setBusy] = useState(false);
  const timer = useRef<number>(undefined);
  useEffect(() => () => window.clearTimeout(timer.current), []);

  return {
    present: changed ?? row,
    changed: changed !== undefined,
    busy,
    /** Whether the press was answered here. */
    press(arrival: string, onChange: () => void) {
      if (!asked) {
        return false;
      }
      setBusy(true);
      timer.current = window.setTimeout(() => {
        setBusy(false);
        if (changed) {
          leave();
          return;
        }
        setChanged(madeUpReservation(asked.scenario, row, arrival));
        onChange();
      }, MADE_UP_ANSWER_MS);

      return true;
    },
  };
}
