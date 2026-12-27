import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useNotify } from '../../../shared/notify';
import { freeRoomsKey } from '../../rooms/read-model';
import { confirmByOf, readAgain, readListsAgain, readOne, reservationKey, type Reservation } from '../read-model';
import { performAction, type ActionOutcome, type ReservationAction } from './performAction';

/** What the panel has to say after an action, on top of the reservation. */
export type ActionNotice = 'changed' | 'forbidden' | 'refused';

/**
 * The action of a reservation that is under way, and what its answer means for the panel. `readAt`: when the shown
 * reservation was read.
 */
export function useReservationActions(reservation: Reservation, readAt: number) {
  const { t } = useTranslation();
  const notify = useNotify();
  const navigate = useNavigate();
  const queries = useQueryClient();
  // A mutation, so that an ended sign-in starts again. It does not wait for the browser to say it is online.
  const { mutateAsync } = useMutation({
    mutationFn: (write: () => Promise<ActionOutcome>) => write(),
    networkMode: 'always',
  });
  const [busy, setBusy] = useState<string>();
  const [failed, setFailed] = useState<string>();
  const [notice, setNotice] = useState<ActionNotice>();
  const [unreadSince, setUnreadSince] = useState<number>();
  const [expired, setExpired] = useState<number>();
  const [late, setLate] = useState(false);
  // Also for a second press before the next rendering.
  const sending = useRef(false);
  // An answer that comes after the user went elsewhere changes nothing there.
  const here = useRef(true);
  useEffect(() => {
    here.current = true;

    return () => void (here.current = false);
  }, []);

  const { reservationId, hotelId } = reservation;
  /** Lists, numbers and free rooms: what an action may have changed beside the reservation. */
  const readAround = () => {
    void readListsAgain(queries, hotelId);
    void queries.invalidateQueries({ queryKey: freeRoomsKey(hotelId) });
  };

  const answered = async (button: string, action: ReservationAction, outcome: ActionOutcome) => {
    if (outcome.kind === 'failed') {
      setFailed(button);
      return;
    }
    if (outcome.kind === 'forbidden') {
      setNotice('forbidden');
      return;
    }
    if (outcome.kind === 'done' && outcome.newReservationId) {
      readAround();
      const { newReservationId, oldKept } = outcome;
      void navigate({
        to: '/reservations/$reservationId',
        params: { reservationId: newReservationId },
        search: true,
        replace: true,
        resetScroll: false,
        state: { reservedAgain: { id: newReservationId, oldKept } } as never,
      });
      return;
    }
    // What was read instead of sending is shown as it is; otherwise the present state is read now.
    let read = true;
    if (outcome.kind === 'changed' && outcome.present) {
      queries.setQueryData(reservationKey(reservationId), outcome.present);
    } else {
      read = await readOne(queries, reservationId);
    }
    readAround();
    if (!here.current) {
      return;
    }
    if (outcome.kind === 'done') {
      // Done, whatever the reading says.
      if (read) {
        notify(t(action === 'cancel' ? 'reservation.cancelledDone' : 'reservation.confirmedDone'));
      } else {
        setUnreadSince(readAt);
      }
    } else if (outcome.kind === 'changed') {
      // Without the present state nothing can be said about it: pressing again reads first.
      if (read) {
        setNotice('changed');
      } else {
        setFailed(button);
      }
    } else if (outcome.kind === 'refused') {
      setNotice('refused');
    } else if (outcome.kind === 'expired') {
      setExpired(confirmByOf(reservation));
    } else {
      setLate(true);
    }
  };

  /** `button`: the id of the pressed one, where a failure is said. */
  const run = async (button: string, action: ReservationAction) => {
    if (sending.current) {
      return;
    }
    sending.current = true;
    setBusy(button);
    setFailed(undefined);
    setNotice(undefined);
    setUnreadSince(undefined);
    const outcome = await mutateAsync(() => performAction(action, reservation)).catch(
      (): ActionOutcome => ({ kind: 'failed' }),
    );
    if (here.current) {
      await answered(button, action, outcome);
    } else {
      void readAgain(queries, hotelId);
    }
    sending.current = false;
    if (here.current) {
      setBusy(undefined);
    }
  };

  return {
    busy,
    failed,
    notice,
    /** Done, and the state after it is not read yet. Any later reading ends this. */
    unread: unreadSince === readAt,
    /** The end of a countdown that the server says is over, whatever the clock here says. */
    expired,
    /** The server says the day of arrival is no longer in the future. */
    late,
    run,
    /** After an action whose new state could not be read: reads, and does not repeat the action. */
    readAfterAll: () => {
      void readOne(queries, reservationId);
      readAround();
    },
  };
}
