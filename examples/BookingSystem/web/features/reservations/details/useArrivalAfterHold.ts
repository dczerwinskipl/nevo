import { useRouterState } from '@tanstack/react-router';
import { useEffect, useState, type RefObject } from 'react';

import { withoutSlash } from '../../../shared/panel/panel';
import { useArrivalHandoff, type JustHeld } from '../arrivalHandoff';

/**
 * Single owner of the arrival state for one reservation panel: reads either `location.state.justHeld` (from a direct
 * navigation) or the context handoff (from `history.back()` out of Change dates), keeping it for the current details
 * view and clearing the context in an effect once received.
 */
export function useJustHeld(reservationId: string, active: boolean): JustHeld | undefined {
  const { fromRoute, onDetails } = useRouterState({
    select: (router) => {
      const { justHeld } = router.location.state as { justHeld?: JustHeld };

      return {
        fromRoute: justHeld?.id === reservationId ? justHeld : undefined,
        onDetails: withoutSlash(router.location.pathname) === `/reservations/${reservationId}`,
      };
    },
  });
  const { arrival, clear } = useArrivalHandoff();
  const [fromBack, setFromBack] = useState<JustHeld>();
  const shown = active && onDetails;

  if (!shown && fromBack !== undefined) {
    setFromBack(undefined);
  }
  const incoming = shown && arrival?.id === reservationId ? arrival : undefined;
  if (incoming && incoming !== fromBack) {
    setFromBack(incoming);
  }

  useEffect(() => {
    if (incoming) {
      clear();
    }
  }, [incoming, clear]);

  return fromRoute ?? (shown && fromBack?.id === reservationId ? fromBack : undefined);
}

/**
 * Arrival at the reservation panel after a first hold, "Reserve again", or holding new dates: moves focus to the state
 * block, as after any action whose button is gone.
 */
export function useArrivalFocus(arrived: JustHeld | undefined, state: RefObject<HTMLElement | null>) {
  const focusState = arrived !== undefined && arrived.unreadSince === undefined;
  useEffect(() => {
    if (!focusState) {
      return;
    }
    // After the panel has opened and Nevo UI has tried its own focus.
    const timer = setTimeout(() => state.current?.focus(), 300);

    return () => clearTimeout(timer);
  }, [arrived, focusState, state]);
}
