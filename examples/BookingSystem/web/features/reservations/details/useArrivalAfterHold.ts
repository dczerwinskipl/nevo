import { useRouterState } from '@tanstack/react-router';
import { useEffect, useState, type RefObject } from 'react';

import { withoutSlash } from '../../../shared/panel/panel';
import { takeArrivalHandoff, type JustHeld } from '../arrivalHandoff';

/** Missing when this reservation was not reached from a hold or date change. */
export function useJustHeld(reservationId: string) {
  const { fromRoute, onDetails } = useRouterState({
    select: (router) => {
      const { justHeld } = router.location.state as { justHeld?: JustHeld };

      return {
        fromRoute: justHeld?.id === reservationId ? justHeld : undefined,
        onDetails: withoutSlash(router.location.pathname) === `/reservations/${reservationId}`,
      };
    },
  });
  const [fromBack, setFromBack] = useState<JustHeld | undefined>(() =>
    onDetails ? takeArrivalHandoff(reservationId) : undefined,
  );
  useEffect(() => {
    if (!onDetails) {
      return;
    }
    const next = takeArrivalHandoff(reservationId);
    if (next) {
      setFromBack(next);
    }
  }, [onDetails, reservationId]);

  return fromRoute ?? (fromBack?.id === reservationId ? fromBack : undefined);
}

/**
 * Arrival at the reservation panel after a first hold, "Reserve again", or holding new dates: moves focus to the state
 * block, as after any action whose button is gone, and exposes any notice carried over.
 */
export function useArrivalAfterHold(reservationId: string, state: RefObject<HTMLElement | null>) {
  const arrived = useJustHeld(reservationId);
  const focusState = arrived !== undefined && arrived.unreadSince === undefined;
  useEffect(() => {
    if (!focusState) {
      return;
    }
    // After the panel has opened and Nevo UI has tried its own focus.
    const timer = setTimeout(() => state.current?.focus(), 300);

    return () => clearTimeout(timer);
  }, [arrived, focusState, state]);

  return {
    arrived,
    oldKept: arrived?.oldKept === true,
    changed: arrived?.changed === true,
    unreadSince: arrived?.unreadSince,
  };
}
