import { useQueryClient } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useNotify } from '../../../shared/notify';
import { freeRoomsKey } from '../../rooms/read-model';
import { readAgain, type Reservation } from '../read-model';
import { sendReservationAction, type ReservationAction } from './api';

/** What the panel has to say after an action, on top of the reservation. */
export type ActionNotice = 'changed' | 'forbidden' | 'unread' | 'refused';

/** The action of a reservation that is under way, and what its answer means for the panel. */
export function useReservationActions() {
  const { t } = useTranslation();
  const notify = useNotify();
  const navigate = useNavigate();
  const queries = useQueryClient();
  const [busy, setBusy] = useState<string>();
  const [failed, setFailed] = useState<string>();
  const [notice, setNotice] = useState<ActionNotice>();
  // An answer that comes after the user went elsewhere changes nothing there.
  const here = useRef(true);
  useEffect(() => {
    here.current = true;

    return () => void (here.current = false);
  }, []);

  /** `button`: the id of the pressed one, where a failure is said. */
  const run = async (button: string, action: ReservationAction, reservation: Reservation) => {
    setBusy(button);
    setFailed(undefined);
    setNotice(undefined);
    const outcome = await sendReservationAction(action, reservation);
    const read = () => void readAgain(queries, reservation.hotelId);
    if (!here.current) {
      read();
      return;
    }
    setBusy(undefined);
    if (outcome.kind === 'failed') {
      setFailed(button);
    } else if (outcome.kind === 'expired') {
      read();
    } else if (outcome.kind !== 'done') {
      setNotice(outcome.kind);
      // Somebody was faster: the room is not the free one it was.
      if (outcome.kind === 'refused') {
        void queries.invalidateQueries({ queryKey: freeRoomsKey(reservation.hotelId) });
      }
      if (outcome.kind === 'changed' || outcome.kind === 'refused') {
        read();
      }
    } else if (outcome.newReservationId) {
      read();
      void navigate({
        to: '/reservations/$reservationId',
        params: { reservationId: outcome.newReservationId },
        search: true,
        replace: true,
        resetScroll: false,
        state: { reservedAgain: { id: outcome.newReservationId, oldKept: outcome.oldKept } } as never,
      });
    } else {
      notify(t(action === 'cancel' ? 'reservation.cancelledDone' : 'reservation.confirmedDone'));
      read();
    }
  };

  return {
    busy,
    failed,
    notice,
    run,
    /** After an action whose new state could not be read: reads, and does not repeat the action. */
    readAfterAll: (hotelId: string) => {
      setNotice(undefined);
      void readAgain(queries, hotelId);
    },
  };
}
