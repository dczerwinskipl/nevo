import { useQueryClient } from '@tanstack/react-query';
import { useNavigate, useRouterState, useSearch } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import type { Answer } from '../../../shared/api/answer';
import { useFailureHotel, useHotel } from '../../../shared/hotel';
import { useNotify } from '../../../shared/notify';
import { Translated, useFailures } from '../../../shared/panel/failures';
import { searchWithout, withoutSlash } from '../../../shared/panel/panel';
import { sayChangedSince } from '../../../shared/step/operation';
import { useOperation } from '../../../shared/step/useOperation';
import { useStepStore } from '../../../shared/step/useStep';
import { useStepOutcome } from '../../../shared/step/useStepOutcome';
import { freeRoomsKey } from '../../rooms/read-model';
import { getReservation, useAfterReservationChange } from '../read-model';
import { noteArrival } from '../reservationStep';
import { StaySubject } from '../StaySubject';
import { holdRefusal } from './holdRefusal';
import { reserveOperation } from './operations';
import type { Stay } from './stayDays';
import { CHOOSE, NEW_RESERVATION_SEARCH, SUMMARY } from './useStay';

const STEP = 'new-reservation/summary';
const CHOOSE_STEP = 'new-reservation/choose';

export interface ChooseRefusal {
  refusal: 'taken' | 'arrival';
  room: string;
}

interface ReserveOutcome {
  choice?: string;
  busy?: boolean;
  status?: 'failed' | 'forbidden';
}

const EMPTY: ReserveOutcome = {};

/**
 * Reserves a room from the summary step, owned by the step store so layout switches keep the running request and
 * answer without a page-level React context. Keeps `busy` across the post-replay read so a second press cannot send
 * another reservation.
 */
export function useReserveRoom() {
  const { hotelId, may } = useHotel();
  const failureHotel = useFailureHotel();
  const { tell } = useFailures();
  const { t } = useTranslation();
  const notify = useNotify();
  const queries = useQueryClient();
  const navigate = useNavigate();
  const store = useStepStore();
  const { readLists } = useAfterReservationChange();
  const operation = useOperation(reserveOperation, STEP);
  const outcome = useStepOutcome<ReserveOutcome>(EMPTY, STEP);

  const onSummary = useRouterState({ select: ({ location }) => withoutSlash(location.pathname) === SUMMARY });
  const { stayRoom, arrival, departure } = useSearch({ strict: false });
  const choice = onSummary ? JSON.stringify([hotelId, stayRoom, arrival, departure]) : undefined;
  const sameChoice = outcome.state.choice === choice;
  const busy = outcome.busy === 'reserve' || (sameChoice && outcome.state.busy === true);
  const status = busy ? 'busy' : sameChoice ? outcome.state.status : undefined;

  /** The room was refused: to the first step, which says why via the step store. */
  const backToRooms = (refusal: 'taken' | 'arrival', room: string) => {
    store.setNextOutcome(CHOOSE_STEP, { refusal, room } satisfies ChooseRefusal);
    void navigate({
      to: CHOOSE,
      replace: true,
      resetScroll: false,
      search: true,
    });
  };

  /** The reservation that is now held, in its own panel. */
  const open = (reservationId: string, room: string) => {
    store.setNote(`reservation:${reservationId}/details`, 'held');
    noteArrival(store, reservationId, { room });
    void navigate({
      to: '/reservations/$reservationId',
      params: { reservationId },
      replace: true,
      resetScroll: false,
      search: (search: object) => searchWithout(search, NEW_RESERVATION_SEARCH),
    });
  };

  async function reserve(room: { roomId: string; name: string }, stay: Stay) {
    if (!hotelId || !choice || operation.running || busy) {
      return;
    }
    const targetHotelId = hotelId;
    const pressedChoice = choice;
    const pressed = outcome.press();
    outcome.update(() => ({ choice: pressedChoice, busy: true, status: undefined }));
    const hotel = failureHotel(targetHotelId);
    const settled = await operation.run(
      {
        reservationId: crypto.randomUUID(),
        hotelId: targetHotelId,
        roomId: room.roomId,
        start: stay.arrival.toString(),
        end: stay.departure.toString(),
      },
      'reserve',
    );
    if (!settled) {
      outcome.update(() => ({ choice: pressedChoice, busy: false, status: undefined }));
      return;
    }
    const { answer, contents } = settled;
    const result = answer.kind === 'done' ? ('held' as const) : holdRefusal(answer);
    if (result === 'forbidden' && may('reservations.manage') === undefined) {
      void queries.invalidateQueries({ queryKey: ['my-rights', 'reservations'] });
    }
    if (result === 'held' || result === 'taken') {
      // Do not offer the lost room from a cached list while the new answer is on its way.
      void queries.resetQueries({ queryKey: freeRoomsKey(targetHotelId) });
    }
    if (result === 'held') {
      void readLists(targetHotelId);
    }
    if (result === 'failed') {
      // The hold may have been stored although the answer was lost: refresh lists and free rooms so it is visible.
      void readLists(targetHotelId);
      void queries.invalidateQueries({ queryKey: freeRoomsKey(targetHotelId) });
    }
    if (pressed.left() || pressed.overtaken()) {
      if (result === 'held') {
        notify(t('reservations.waitingDone'));
      } else {
        tell({
          title: <Translated id="reservation.reserveFailed" values={{ room: room.name }} />,
          subject: <StaySubject end={contents.end} room={room.name} start={contents.start} />,
          hotel,
        });
      }
      return;
    }
    if (result === 'failed' || result === 'forbidden') {
      if (result === 'forbidden') {
        store.forget(STEP);
      }
      outcome.update(() => ({ choice: pressedChoice, busy: false, status: result }));
      return;
    }
    if (result !== 'held') {
      outcome.update(() => ({ choice: pressedChoice, busy: false, status: undefined }));
      backToRooms(result, room.name);
      return;
    }
    if (settled.repeated && answer.kind === 'done') {
      const made = await getReservation(contents.reservationId).catch(() => undefined);
      if (pressed.left() || pressed.overtaken()) {
        return;
      }
      sayChangedSince(`reservation:${contents.reservationId}/details`, t('reservations.reserve'), answer.version, made?.version);
    }
    open(contents.reservationId, room.name);
  }

  /** Says a refusal that "Try again" was answered with, as after a press of the button. */
  function report(answer: Exclude<Answer, { kind: 'done' }>, room: string) {
    const result = holdRefusal(answer);
    if (result === 'failed' || result === 'forbidden') {
      if (result === 'forbidden') {
        store.forget(STEP);
      }
      outcome.update(() => ({ choice, status: result }));
    } else {
      backToRooms(result, room);
    }
  }

  return { status, reserve, open, report };
}
