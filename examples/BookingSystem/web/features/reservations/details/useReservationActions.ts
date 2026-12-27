import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { useEffect, useRef, useState, type RefObject } from 'react';
import { useTranslation } from 'react-i18next';

import { useNotify } from '../../../shared/notify';
import { freeRoomsKey } from '../../rooms/read-model';
import type { JustHeld } from '../arrivalHandoff';
import { confirmByOf, readAgain, readListsAgain, readOne, reservationKey, type Reservation } from '../read-model';
import type { ActionOutcome } from '../writeOutcome';
import { performAction, type ReservationAction } from './performAction';

/** What the last action ended with, where the panel has something to say about it. */
type Ending =
  /** `button`: the id of the pressed one, where the failure is said. */
  | { kind: 'failed'; button: string }
  | { kind: 'changed' | 'forbidden' | 'refused' }
  /** Done, and the state after it could not be read. `since`: the last reading there was then. */
  | { kind: 'unread'; since: number };

/** What the server has said about the reservation in answer to an action. It holds beyond the next one. */
interface Said {
  /** The countdown that is over, and when the server said so. */
  expired?: { confirmBy: number | undefined; at: number };
  /** The day of arrival is no longer in the future. */
  late?: boolean;
}

const endingOfArrival = (arrived?: JustHeld): Ending | undefined =>
  arrived?.changed
    ? { kind: 'changed' }
    : arrived?.unreadSince !== undefined
      ? { kind: 'unread', since: arrived.unreadSince }
      : undefined;

/**
 * The action of a reservation that is under way, and what its answer means for the panel. `readAt`: when the shown
 * reservation was read. `state`: the block that says the state, for the focus.
 */
export function useReservationActions(
  reservation: Reservation,
  readAt: number,
  state: RefObject<HTMLElement | null>,
  arrived?: JustHeld,
) {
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
  const [ending, setEnding] = useState<Ending | undefined>(() => endingOfArrival(arrived));
  const [seenArrival, setSeenArrival] = useState(arrived);
  if (arrived !== seenArrival) {
    setSeenArrival(arrived);
    const next = endingOfArrival(arrived);
    if (next) {
      setEnding(next);
    }
  }
  const [said, setSaid] = useState<Said>({});
  // Also for a second press before the next rendering.
  const sending = useRef(false);
  const unanswered = useRef<ReservationAction>(undefined);
  // An answer that comes after the user went elsewhere changes nothing there.
  const here = useRef(true);
  useEffect(() => {
    here.current = true;

    return () => void (here.current = false);
  }, []);

  const unread = ending?.kind === 'unread' && ending.since === readAt;
  // "Try again" after an unread action goes away: the state that takes its place gets the focus.
  const readingAfterAll = useRef(false);
  useEffect(() => {
    if (!unread && readingAfterAll.current) {
      readingAfterAll.current = false;
      state.current?.focus();
    }
  }, [unread, state]);

  const { reservationId, hotelId } = reservation;
  /** Lists, numbers and free rooms: what an action may have changed beside the reservation. */
  const readAround = () => {
    void readListsAgain(queries, hotelId);
    void queries.invalidateQueries({ queryKey: freeRoomsKey(hotelId) });
  };

  const answered = async (button: string, action: ReservationAction, outcome: ActionOutcome) => {
    if (outcome.kind === 'failed') {
      // A failed preliminary read says nothing about an earlier unanswered write.
      if (outcome.unanswered) unanswered.current = action;
      setEnding({ kind: 'failed', button });
      return;
    }
    unanswered.current = undefined;
    if (outcome.kind === 'forbidden') {
      setEnding({ kind: 'forbidden' });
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
        state: { justHeld: { id: newReservationId, oldKept } } as never,
      });
      return;
    }
    // What was read instead of sending is shown as it is; otherwise the present state is read now.
    let read = true;
    if ((outcome.kind === 'changed' || outcome.kind === 'done') && outcome.present) {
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
        const message =
          action === 'cancel'
            ? 'reservation.cancelledDone'
            : action === 'withdraw'
              ? 'dates.kept'
              : reservation.proposal
                ? 'dates.confirmed'
                : 'reservation.confirmedDone';
        notify(t(message));
      } else {
        // Also the readings made while the action was under way are older than it.
        setEnding({ kind: 'unread', since: queries.getQueryState(reservationKey(reservationId))?.dataUpdatedAt ?? 0 });
      }
    } else if (outcome.kind === 'changed') {
      // Without the present state nothing can be said about it: pressing again reads first.
      setEnding(read ? { kind: 'changed' } : { kind: 'failed', button });
    } else if (outcome.kind === 'refused') {
      setEnding({ kind: 'refused' });
    } else if (outcome.kind === 'expired') {
      const confirmBy = confirmByOf(reservation);
      const at = Date.now();
      setSaid((known) => known.expired && known.expired.confirmBy === confirmBy
        ? known
        : { ...known, expired: { confirmBy, at } });
    } else {
      setSaid((known) => ({ ...known, late: true }));
    }
  };

  const run = async (button: string, action: ReservationAction) => {
    if (sending.current) {
      return;
    }
    sending.current = true;
    setBusy(button);
    setEnding(undefined);
    const before = unanswered.current;
    const outcome = await mutateAsync(() => performAction(action, reservation, before)).catch(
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
    failed: ending?.kind === 'failed' ? ending.button : undefined,
    notice: ending?.kind === 'changed' || ending?.kind === 'forbidden' || ending?.kind === 'refused' ? ending.kind : undefined,
    /** Done, and the state after it is not read yet. Any later reading ends this. */
    unread,
    /** When the server said that the time of the present countdown is over, whatever the clock here says. */
    expiredAt: said.expired?.confirmBy === confirmByOf(reservation) ? said.expired?.at : undefined,
    /** The server says the day of arrival is no longer in the future. */
    late: said.late === true,
    run,
    /** After an action whose new state could not be read: reads, and does not repeat the action. */
    readAfterAll: () => {
      readingAfterAll.current = true;
      void readOne(queries, reservationId);
      readAround();
    },
  };
}
