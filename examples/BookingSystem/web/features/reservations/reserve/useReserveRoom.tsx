import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useNavigate, useRouterState } from '@tanstack/react-router';
import { createContext, useContext, useLayoutEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel, useHotelLabel } from '../../../shared/hotel';
import { useNotify } from '../../../shared/notify';
import { Translated, useFailures } from '../../../shared/panel/failures';
import { searchWithout, withoutSlash } from '../../../shared/panel/panel';
import { freeRoomsKey } from '../../rooms/read-model';
import { makeReservation, operationId, type NewReservation } from '../api';
import { readListsAgain } from '../read-model';
import { StaySubject } from '../StaySubject';
import { holdRefusal } from './holdRefusal';
import type { Stay } from './stayDays';
import { CHOOSE, NEW_RESERVATION_SEARCH, SUMMARY } from './useStay';

interface Attempt {
  request: NewReservation;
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
  const { mutateAsync } = useMutation({
    mutationFn: (request: NewReservation) => makeReservation(request),
    networkMode: 'always',
  });
  // A list filter can change while the summary stays open. Only leaving or changing the choice ends this attempt.
  const choice = useRouterState({
    select: ({ location }) => {
      if (withoutSlash(location.pathname) !== SUMMARY) return undefined;
      const { stayRoom, arrival, departure } = location.search as Partial<Record<string, unknown>>;
      return JSON.stringify([hotelId, stayRoom, arrival, departure]);
    },
  });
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
    const request = attemptRef.current?.request ?? {
      operationId: operationId(),
      reservationId: crypto.randomUUID(),
      hotelId,
      roomId: room.roomId,
      start: stay.arrival.toString(),
      end: stay.departure.toString(),
    };
    const attempt: Attempt = { request, status: 'busy' };
    attemptRef.current = attempt;
    setStatus('busy');
    const hotel = { id: request.hotelId, name: hotelLabel(request.hotelId, hotelName) };
    const result = await mutateAsync(request).then(() => 'held' as const, holdRefusal);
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
          subject: <StaySubject end={request.end} room={room.name} start={request.start} />,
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
      void navigate({
        to: CHOOSE,
        replace: true,
        resetScroll: false,
        search: true,
        state: { refusal: result, room: room.name },
      });
      return;
    }
    void navigate({
      to: '/reservations/$reservationId',
      params: { reservationId: request.reservationId },
      replace: true,
      resetScroll: false,
      search: ((search: object) => searchWithout(search, NEW_RESERVATION_SEARCH)),
      state: { justHeld: { id: request.reservationId, room: room.name } },
    });
  }

  return { status, reserve };
}

export const ReserveRoom = createContext<ReturnType<typeof useReservationRequest> | undefined>(undefined);

/**
 * `undefined` outside the reservations page: after a jump from the summary straight to another place, a phone draws the
 * summary that was left once more, in the page of that place.
 */
export const useReserveRoom = () => useContext(ReserveRoom);
