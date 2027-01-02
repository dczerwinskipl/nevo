import { useQueryClient } from '@tanstack/react-query';

import type { Answer } from '../../shared/api/answer';
import { useFailureHotel } from '../../shared/hotel';
import { useNotify } from '../../shared/notify';
import { Translated, useFailures, type LeftFailure } from '../../shared/panel/failures';
import { sayChangedSince } from '../../shared/step/operation';
import { stepStore, type StepPress, type Steps } from '../../shared/step/steps';
import { useStepStore } from '../../shared/step/useStep';
import { useStepOutcome } from '../../shared/step/useStepOutcome';
import { freeRoomsKey } from '../rooms/read-model';
import { confirmByOf, useAfterReservationChange, type Reservation } from './read-model';
import { refusalOf, type ReservationOutcome } from './reservationRefusal';
import { StaySubject } from './StaySubject';

/** In-memory arrival handoff into a reservation panel (never persisted to sessionStorage — N9, K13). */
export interface ArrivalNote {
  /** Room name for a first hold. */
  room?: string;
  /** New dates were held, but the reading after it failed. */
  unreadSince?: number;
  /** Whether arriving should move focus to the state block once. */
  focus?: boolean;
}

/** What the last action ended with, where the panel has something to say about it. */
export type ReservationEnding =
  /** `button`: the id of the pressed one, where the failure is said. */
  | { kind: 'failed'; button: string }
  | { kind: 'changed' | 'forbidden' | 'refused' }
  /** Done, and the state after it could not be read. `since`: the last reading there was then. */
  | { kind: 'unread'; since: number };

/** What the server has said about the reservation in answer to an action. It holds beyond the next one. */
export interface ReservationSaid {
  /** The countdown that is over, and when the server said so. */
  expired?: { confirmBy: number | undefined; at: number };
  /** The day of arrival is no longer in the future. */
  late?: boolean;
}

export interface ReservationStepState {
  busy?: string;
  ending?: ReservationEnding;
  said: ReservationSaid;
  arrived?: ArrivalNote;
}

const EMPTY: ReservationStepState = { said: {} };

export type ReservationFailedTitleKey =
  | 'reservation.confirmFailed'
  | 'dates.changeFailed'
  | 'reservation.reserveFailed'
  | 'reservation.cancelFailed';

/** The sentence about each reservation action that did not happen, by its button. */
export const FAILED_TITLES: Readonly<Record<string, ReservationFailedTitleKey>> = {
  confirm: 'reservation.confirmFailed',
  confirmNew: 'reservation.confirmFailed',
  tryConfirm: 'reservation.confirmFailed',
  keepPresent: 'dates.changeFailed',
  reserveAgain: 'reservation.reserveFailed',
  cancel: 'reservation.cancelFailed',
};

/** Records an in-memory arrival into a reservation panel so focus and unread state survive navigation without location.state. */
export function noteArrival(store: Steps, reservationId: string, arrival: Omit<ArrivalNote, 'focus'>) {
  const step = `reservation:${reservationId}/details`;
  store.setNextOutcome(step, {
    said: {},
    arrived: { ...arrival, focus: arrival.unreadSince === undefined },
    ending: arrival.unreadSince !== undefined ? { kind: 'unread', since: arrival.unreadSince } : undefined,
  } satisfies ReservationStepState);
}

/** In-memory state of the open reservation details step: running action, last ending, server-said flags, and arrival. */
export function useReservationStep() {
  const outcome = useStepOutcome<ReservationStepState>(EMPTY);

  return {
    step: outcome.step,
    busy: outcome.state.busy ?? outcome.busy,
    ending: outcome.state.ending,
    said: outcome.state.said,
    arrived: outcome.state.arrived,
    press: outcome.press,
    start: (button: string) => outcome.update((prev) => ({ ...prev, busy: button, ending: undefined })),
    clearEnding: () => outcome.update((prev) => ({ ...prev, busy: undefined, ending: undefined })),
    setEnding: (ending: ReservationEnding | undefined) =>
      outcome.update((prev) => ({ ...prev, busy: undefined, ending })),
    markExpired: (confirmBy: number | undefined) =>
      outcome.update((prev) =>
        prev.said.expired?.confirmBy === confirmBy
          ? { ...prev, busy: undefined, ending: undefined }
          : { ...prev, busy: undefined, ending: undefined, said: { ...prev.said, expired: { confirmBy, at: Date.now() } } },
      ),
    markLate: () =>
      outcome.update((prev) => ({ ...prev, busy: undefined, ending: undefined, said: { ...prev.said, late: true } })),
    clearArrivalFocus: () =>
      outcome.update((prev) => (prev.arrived?.focus ? { ...prev, arrived: { ...prev.arrived, focus: false } } : prev)),
  };
}

export type ReservationStep = ReturnType<typeof useReservationStep>;

/**
 * Shared settlement of a reservation details write (confirm, cancel, withdraw-change, reserve-again):
 * reads the present state, notifies or reports changed-since on replay, or reports failures above the button or list.
 */
export function useSettleReservationAction(reservation: Reservation, stepState: ReservationStep) {
  const notify = useNotify();
  const { tell } = useFailures();
  const failureHotel = useFailureHotel();
  const queries = useQueryClient();
  const store = useStepStore();
  const { readOne, readLists, readAll, version, updatedAt } = useAfterReservationChange();
  const { reservationId, hotelId, roomName, start, end } = reservation;

  const readAround = () => {
    void readLists(hotelId);
    void queries.invalidateQueries({ queryKey: freeRoomsKey(hotelId) });
  };

  const leftFailure = (button: string): LeftFailure | undefined => {
    const title = FAILED_TITLES[button];
    if (!title) {
      return undefined;
    }

    return {
      title: <Translated id={title} values={{ room: roomName ?? '' }} />,
      subject: <StaySubject end={end} room={roomName} start={start} />,
      hotel: failureHotel(hotelId),
    };
  };

  async function settle({
    pressed,
    button,
    actionLabel,
    doneMessage,
    answer,
    repeated,
  }: {
    pressed: StepPress;
    button: string;
    actionLabel: string;
    doneMessage?: string;
    answer: Answer;
    repeated: boolean;
  }) {
    const outcome: ReservationOutcome = refusalOf(answer);
    const repeatedVersion = repeated && answer.kind === 'done' ? answer.version : undefined;

    if (pressed.left()) {
      void readAll(hotelId);
      if (outcome !== 'done') {
        const failure = leftFailure(button);
        if (failure) {
          tell(failure);
        }
      }
      return;
    }

    if (outcome === 'failed') {
      readAround();
      stepState.setEnding({ kind: 'failed', button });
      return;
    }
    if (outcome === 'forbidden') {
      store.forget(stepState.step);
      stepState.setEnding({ kind: 'forbidden' });
      return;
    }

    const read = await readOne(reservationId);
    readAround();
    if (pressed.left()) {
      if (outcome !== 'done') {
        const failure = leftFailure(button);
        if (failure) {
          tell(failure);
        }
      }
      return;
    }

    if (outcome === 'done') {
      if (!read) {
        stepState.setEnding({ kind: 'unread', since: updatedAt(reservationId) });
        return;
      }
      const present = version(reservationId);
      if (!sayChangedSince(stepState.step, actionLabel, repeatedVersion, present) && doneMessage) {
        notify(doneMessage);
      }
      stepState.clearEnding();
    } else if (outcome === 'changed') {
      stepState.setEnding(read ? { kind: 'changed' } : { kind: 'failed', button });
    } else if (outcome === 'refused') {
      stepState.setEnding({ kind: 'refused' });
    } else if (outcome === 'expired') {
      stepState.markExpired(confirmByOf(reservation));
    } else {
      stepState.markLate();
    }
  }

  /** Reports a non-done answer that "Try again" in RecoveryNotice received, as after a press of the button. */
  function reportFailure(button: string, actionLabel: string, answer: Answer) {
    void settle({
      pressed: stepState.press(),
      button,
      actionLabel,
      answer,
      repeated: false,
    });
  }

  return { settle, reportFailure, readAround, leftFailure, readOne, readAll };
}

/** Clear the persisted "held" note once the reservation has been read. */
export function clearHeldNote(step: string) {
  const store = stepStore();
  if (store.note(step) === 'held') {
    store.setNote(step, undefined);
  }
}
