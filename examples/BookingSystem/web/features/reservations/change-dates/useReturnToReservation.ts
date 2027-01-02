import { useNavigate, useRouter, useRouterState } from '@tanstack/react-router';
import { useCallback, useRef } from 'react';

import { useStepStore } from '../../../shared/step/useStep';
import { noteArrival } from '../reservationStep';

/** Goes from "Change dates" back to the panel of the reservation, once, handing arrival state via the step store. */
export function useReturnToReservation(reservationId: string) {
  const navigate = useNavigate();
  const router = useRouter();
  const store = useStepStore();
  const fromPanel = useRouterState({ select: (state) => state.location.state.fromPanel === reservationId });
  const leaving = useRef(false);

  const leave = useCallback(
    (arrival: { unreadSince?: number }) => {
      if (leaving.current) {
        return;
      }
      leaving.current = true;
      noteArrival(store, reservationId, arrival);
      if (fromPanel) {
        router.history.back();
        return;
      }
      void navigate({
        to: '/reservations/$reservationId',
        params: { reservationId },
        search: true,
        replace: true,
        resetScroll: false,
      });
    },
    [fromPanel, navigate, reservationId, router, store],
  );
  const isLeaving = useCallback(() => leaving.current, []);

  return { leave, isLeaving };
}
