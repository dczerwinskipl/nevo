import { useRouterState } from '@tanstack/react-router';
import { useEffect, type RefObject } from 'react';

/**
 * State carried into the panel of a reservation after holding it from the summary, from "Reserve again", or from
 * "Change dates". Only "Reserve again" has a former reservation (`oldKept`); only a first hold has `room`.
 */
export interface JustHeld {
  id: string;
  oldKept?: boolean;
  room?: string;
  /** Somebody changed the reservation while proposing new dates. */
  changed?: boolean;
  /** New dates were held, but the reading after it failed. */
  unreadSince?: number;
}

/** Missing when this reservation was not reached from a hold or date change. */
export function useJustHeld(reservationId: string) {
  return useRouterState({
    select: (router) => {
      const { justHeld } = router.location.state as { justHeld?: JustHeld };

      return justHeld?.id === reservationId ? justHeld : undefined;
    },
  });
}

/**
 * Arrival at the reservation panel after a first hold, "Reserve again", or holding new dates: moves focus to the state
 * block, as after any action whose button is gone, and exposes any notice carried over.
 */
export function useArrivalAfterHold(reservationId: string, state: RefObject<HTMLElement | null>) {
  const arrived = useJustHeld(reservationId);
  const here = arrived !== undefined;
  useEffect(() => {
    if (!here) {
      return;
    }
    // After the panel has opened and Nevo UI has tried its own focus.
    const timer = setTimeout(() => state.current?.focus(), 300);

    return () => clearTimeout(timer);
  }, [here, state]);

  return {
    oldKept: arrived?.oldKept === true,
    changed: arrived?.changed === true,
    unreadSince: arrived?.unreadSince,
  };
}
