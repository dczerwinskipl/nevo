import { useNavigate, useRouter, useRouterState } from '@tanstack/react-router';
import { useCallback, useRef } from 'react';

import { useArrivalHandoff } from '../arrivalHandoff';
import '../history';

/** Goes from "Change dates" back to the panel of the reservation, once. */
export function useReturnToReservation(reservationId: string) {
  const navigate = useNavigate();
  const router = useRouter();
  const { handOff } = useArrivalHandoff();
  const fromPanel = useRouterState({ select: (state) => state.location.state.fromPanel === reservationId });
  const leaving = useRef(false);

  const leave = useCallback(
    (arrival: { unreadSince?: number }) => {
      if (leaving.current) {
        return;
      }
      leaving.current = true;
      if (fromPanel) {
        handOff({ id: reservationId, ...arrival });
        router.history.back();
        return;
      }
      void navigate({
        to: '/reservations/$reservationId',
        params: { reservationId },
        search: true,
        replace: true,
        resetScroll: false,
        state: { justHeld: { id: reservationId, ...arrival } },
      });
    },
    [fromPanel, handOff, navigate, router, reservationId],
  );
  const isLeaving = useCallback(() => leaving.current, []);

  return { leave, isLeaving };
}
