import { useQueryClient } from '@tanstack/react-query';
import { useNavigate, useRouterState, useSearch } from '@tanstack/react-router';
import { createContext, useContext, useLayoutEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';

import type { Answer } from '../../../shared/api/answer';
import { useHotel, useHotelLabel } from '../../../shared/hotel';
import { useNotify } from '../../../shared/notify';
import { Translated, useFailures } from '../../../shared/panel/failures';
import { searchWithout, withoutSlash } from '../../../shared/panel/panel';
import { runOperation, sayChangedSince } from '../../../shared/step/operation';
import { stepStore } from '../../../shared/step/steps';
import { freeRoomsKey } from '../../rooms/read-model';
import { getReservation, readListsAgain } from '../read-model';
import { StaySubject } from '../StaySubject';
import { holdRefusal } from './holdRefusal';
import { reserveOperation } from './operations';
import type { Stay } from './stayDays';
import { CHOOSE, NEW_RESERVATION_SEARCH, SUMMARY } from './useStay';

const STEP = 'new-reservation/summary';

interface Attempt {
  status: 'busy' | 'failed' | 'forbidden';
}

/** Owned by the page so switching between split and phone layouts keeps the request and its answer. */
export function useReservationRequest() {
  const { hotelId, name: hotelName, may } = useHotel();
  const hotelLabel = useHotelLabel();
  const { tell } = useFailures();
  const { t } = useTranslation();
  const notify = useNotify();
  const queries = useQueryClient();
  const navigate = useNavigate();
  // A list filter can change while the summary stays open. Only leaving or changing the choice ends this attempt.
  const onSummary = useRouterState({ select: ({ location }) => withoutSlash(location.pathname) === SUMMARY });
  const { stayRoom, arrival, departure } = useSearch({ strict: false });
  const choice = onSummary ? JSON.stringify([hotelId, stayRoom, arrival, departure]) : undefined;
  const attemptRef = useRef<Attempt>(undefined);
  const [status, setStatus] = useState<Attempt['status']>();
  const [previousChoice, setPreviousChoice] = useState(choice);
  if (previousChoice !== choice) {
    setPreviousChoice(choice);
    setStatus(undefined);
  }
  useLayoutEffect(() => {
    return () => {
      attemptRef.current = undefined;
    };
  }, [choice]);

  async function reserve(room: { roomId: string; name: string }, stay: Stay) {
    if (!hotelId || !choice || attemptRef.current?.status === 'busy') return;
    const attempt: Attempt = { status: 'busy' };
    attemptRef.current = attempt;
    setStatus('busy');
    const hotel = { id: hotelId, name: hotelLabel(hotelId, hotelName) };
    const settled = await runOperation(STEP, reserveOperation, {
      reservationId: crypto.randomUUID(),
      hotelId,
      roomId: room.roomId,
      start: stay.arrival.toString(),
      end: stay.departure.toString(),
    });
    if (!settled) {
      attemptRef.current = undefined;
      setStatus(undefined);
      return;
    }
    const { answer, contents } = settled;
    const result = answer.kind === 'done' ? ('held' as const) : holdRefusal(answer);
    if (result === 'forbidden' && may('reservations.manage') === undefined) {
      void queries.invalidateQueries({ queryKey: ['my-rights', 'reservations'] });
    }
    if (result === 'held' || result === 'taken') {
      // Do not offer the lost room from a cached list while the new answer is on its way.
      void queries.resetQueries({ queryKey: freeRoomsKey(hotelId) });
    }
    if (result === 'held') void readListsAgain(queries, hotelId);
    if (result === 'failed') {
      // The hold may have been stored although the answer was lost: refresh lists and free rooms so it is visible.
      void readListsAgain(queries, hotelId);
      void queries.invalidateQueries({ queryKey: freeRoomsKey(hotelId) });
    }
    if (attemptRef.current !== attempt) {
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
      attempt.status = result;
      setStatus(result);
      return;
    }
    if (result !== 'held') {
      backToRooms(result, room.name);
      return;
    }
    if (settled.repeated && answer.kind === 'done') {
      const made = await getReservation(contents.reservationId).catch(() => undefined);
      if (attemptRef.current !== attempt) {
        return;
      }
      const step = `reservation:${contents.reservationId}/details`;
      sayChangedSince(step, t('reservations.reserve'), answer.version, made?.version);
    }
    open(contents.reservationId, room.name);
  }

  /** The room was refused: to the first step, which says why. */
  const backToRooms = (refusal: 'taken' | 'arrival', room: string) =>
    void navigate({
      to: CHOOSE,
      replace: true,
      resetScroll: false,
      search: true,
      state: { refusal, room },
    });

  /** The reservation that is now held, in its own panel. */
  const open = (reservationId: string, room: string) => {
    stepStore().setNote(`reservation:${reservationId}/details`, 'held');
    void navigate({
      to: '/reservations/$reservationId',
      params: { reservationId },
      replace: true,
      resetScroll: false,
      search: (search: object) => searchWithout(search, NEW_RESERVATION_SEARCH),
      state: { justHeld: { id: reservationId, room } },
    });
  };

  /** Says a refusal that "Try again" was answered with, as after a press of the button. */
  function report(answer: Exclude<Answer, { kind: 'done' }>, room: string) {
    const result = holdRefusal(answer);
    if (result === 'failed' || result === 'forbidden') {
      attemptRef.current = { status: result };
      setStatus(result);
    } else {
      backToRooms(result, room);
    }
  }

  return { status, reserve, open, report };
}

export const ReserveRoom = createContext<ReturnType<typeof useReservationRequest> | undefined>(undefined);

/**
 * `undefined` outside the reservations page: after a jump from the summary straight to another place, a phone draws the
 * summary that was left once more, in the page of that place.
 */
export const useReserveRoom = () => useContext(ReserveRoom);
