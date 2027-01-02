import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel, useHotelLabel } from '../../../shared/hotel';
import { useNotify } from '../../../shared/notify';
import type { LeftFailure } from '../../../shared/panel/failures';
import { useStepAnswer, type Press } from '../../../shared/panel/useStepAnswer';
import { sayChangedSince } from '../../../shared/step/operation';
import { stepStore } from '../../../shared/step/steps';
import { useStep } from '../../../shared/step/useStep';
import { freeRoomsKey } from '../../rooms/read-model';
import type { JustHeld } from '../arrivalHandoff';
import {
  confirmByOf,
  getReservation,
  readAgain,
  readListsAgain,
  readOne,
  reservationKey,
  type Reservation,
} from '../read-model';
import type { ActionOutcome } from '../writeOutcome';
import { failureOf } from './actionFailure';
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

/** What an answer changes in the panel that is open. */
interface Answer {
  ending?: Ending;
  said?: Said;
}

/** The button of each action and what is told once it is done. */
const TEXTS: Record<Exclude<ReservationAction, 'reserveAgain'>, { button: string; done: string }> = {
  confirm: { button: 'reservation.confirm', done: 'reservation.confirmedDone' },
  confirmNew: { button: 'dates.confirmNew', done: 'dates.confirmed' },
  cancel: { button: 'reservation.cancel', done: 'reservation.cancelledDone' },
  withdraw: { button: 'dates.keepPresent', done: 'dates.kept' },
};

const endingOfArrival = (arrived?: JustHeld): Ending | undefined =>
  arrived?.unreadSince !== undefined ? { kind: 'unread', since: arrived.unreadSince } : undefined;

/**
 * The action of a reservation that is under way, and what its answer means for the panel. `readAt`: when the shown
 * reservation was read.
 */
export function useReservationActions(
  reservation: Reservation,
  readAt: number,
  arrived?: JustHeld,
) {
  const { t } = useTranslation();
  const notify = useNotify();
  const navigate = useNavigate();
  const queries = useQueryClient();
  const step = useStep();
  // A mutation, so that an ended sign-in starts again. It does not wait for the browser to say it is online.
  const { mutateAsync } = useMutation({
    mutationFn: (write: () => Promise<ActionOutcome | undefined>) => write(),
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
  // An answer that comes after the user went elsewhere changes nothing there.
  const press = useStepAnswer<Answer>('reservation', (answer) => {
    setEnding(answer.ending);
    setSaid((known) =>
      answer.said?.expired && known.expired?.confirmBy !== answer.said.expired.confirmBy
        ? { ...known, expired: answer.said.expired }
        : answer.said?.late
          ? { ...known, late: true }
          : known,
    );
  });
  const { name: hotelName } = useHotel();
  const hotelLabel = useHotelLabel();

  const unread = ending?.kind === 'unread' && ending.since === readAt;
  const { reservationId, hotelId } = reservation;
  /** Lists, numbers and free rooms: what an action may have changed beside the reservation. */
  const readAround = () => {
    void readListsAgain(queries, hotelId);
    void queries.invalidateQueries({ queryKey: freeRoomsKey(hotelId) });
  };

  /** `failure`: what the list says when the panel is left; missing when the action is done. */
  const answered = async (
    pressed: Press<Answer>,
    button: string,
    action: ReservationAction,
    outcome: ActionOutcome,
    failure: LeftFailure | undefined,
  ) => {
    if (outcome.kind === 'failed') {
      pressed.answer({ ending: { kind: 'failed', button } }, failure);
      return;
    }
    if (outcome.kind === 'forbidden') {
      // What was sent goes with the right.
      stepStore().forget(step);
      pressed.answer({ ending: { kind: 'forbidden' } }, failure);
      return;
    }
    if (outcome.kind === 'done' && outcome.newReservationId) {
      readAround();
      const { newReservationId, repeatedAs } = outcome;
      const newStep = `reservation:${newReservationId}/details`;
      stepStore().setNote(newStep, 'held');
      if (repeatedAs !== undefined) {
        const made = await getReservation(newReservationId).catch(() => undefined);
        sayChangedSince(newStep, t('reservation.reserveAgain'), repeatedAs, made?.version);
      }
      pressed.answer({});
      void navigate({
        to: '/reservations/$reservationId',
        params: { reservationId: newReservationId },
        search: true,
        replace: true,
        resetScroll: false,
        state: { justHeld: { id: newReservationId } },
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
    if (outcome.kind === 'done') {
      // Done, whatever the reading says.
      if (!read) {
        // Also the readings made while the action was under way are older than it.
        const since = queries.getQueryState(reservationKey(reservationId))?.dataUpdatedAt ?? 0;
        pressed.answer({ ending: { kind: 'unread', since } });
        return;
      }
      if (!pressed.left() && action !== 'reserveAgain') {
        const { button: label, done } = TEXTS[action];
        const present = queries.getQueryData<Reservation>(reservationKey(reservationId))?.version;
        if (!sayChangedSince(step, t(label), outcome.repeatedAs, present)) {
          notify(t(done));
        }
      }
      pressed.answer({});
    } else if (outcome.kind === 'changed') {
      // Without the present state nothing can be said about it: pressing again reads first.
      pressed.answer({ ending: read ? { kind: 'changed' } : { kind: 'failed', button } }, failure);
    } else if (outcome.kind === 'refused') {
      pressed.answer({ ending: { kind: 'refused' } }, failure);
    } else if (outcome.kind === 'expired') {
      pressed.answer({ said: { expired: { confirmBy: confirmByOf(reservation), at: Date.now() } } }, failure);
    } else {
      pressed.answer({ said: { late: true } }, failure);
    }
  };

  /** As the reservation is called now, not when the answer comes. */
  const about = () => ({ reservation, hotel: { id: hotelId, name: hotelLabel(hotelId, hotelName) } });

  const run = async (button: string, action: ReservationAction) => {
    if (sending.current) {
      return;
    }
    sending.current = true;
    setBusy(button);
    setEnding(undefined);
    const pressed = press();
    const said = about();
    const outcome = await mutateAsync(() => performAction(step, action, reservation)).catch(
      (): ActionOutcome => ({ kind: 'failed' }),
    );
    if (!outcome) {
      pressed.drop();
    } else if (pressed.left()) {
      void readAgain(queries, hotelId);
      pressed.answer({}, failureOf(button, outcome, said));
    } else {
      await answered(pressed, button, action, outcome, failureOf(button, outcome, said));
    }
    sending.current = false;
    setBusy(undefined);
  };

  /** Says a refusal that "Try again" was answered with, as after a press of the button. */
  const report = (button: string, action: ReservationAction, outcome: ActionOutcome) =>
    void answered(press(), button, action, outcome, failureOf(button, outcome, about()));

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
    report,
    /** After an action whose new state could not be read: reads, and does not repeat the action. */
    readAfterAll: () => {
      void readOne(queries, reservationId);
      readAround();
    },
  };
}
