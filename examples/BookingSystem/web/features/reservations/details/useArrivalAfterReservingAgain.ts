import { useRouterState } from '@tanstack/react-router';
import { useEffect, type RefObject } from 'react';

/** Both ways to a new hold use the same arrival focus. Only "Reserve again" has a former reservation. */
interface ReservedAgain {
  id: string;
  oldKept?: boolean;
  room?: string;
}

/** Missing when this reservation was not reached that way. */
export function useReservedAgain(reservationId: string) {
  return useRouterState({
    select: (router) => {
      const { reservedAgain } = router.location.state as { reservedAgain?: ReservedAgain };

      return reservedAgain?.id === reservationId ? reservedAgain : undefined;
    },
  });
}

/**
 * The panel of the new reservation: the focus goes to its state, as after every action that took its button away, and
 * it says when the former reservation stayed.
 */
export function useArrivalAfterReservingAgain(reservationId: string, state: RefObject<HTMLElement | null>) {
  const arrived = useReservedAgain(reservationId);
  const here = arrived !== undefined;
  useEffect(() => {
    if (!here) {
      return;
    }
    // After the panel has opened and Nevo UI has tried its own focus.
    const timer = setTimeout(() => state.current?.focus(), 300);

    return () => clearTimeout(timer);
  }, [here, state]);

  return { oldKept: arrived?.oldKept === true };
}
