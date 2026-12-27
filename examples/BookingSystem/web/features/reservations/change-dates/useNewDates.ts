import type { CalendarDate } from '@internationalized/date';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { useEffect, useRef, useState } from 'react';

import { isForbidden } from '../../../shared/api/refusal';
import { useHotel } from '../../../shared/hotel';
import { freeRoomsKey, useFreeRooms, useRooms } from '../../rooms/read-model';
import type { StayDays } from '../calendar/choiceOf';
import type { ActionOutcome } from '../details/performAction';
import {
  confirmByOf,
  readAgain,
  readListsAgain,
  readOne,
  reservationKey,
  useClock,
  useRoomReservations,
  type Reservation,
} from '../read-model';
import { blockedNights } from './blockedNights';
import { proposeDates, type ProposedPeriod } from './proposeDates';

export type HoldEnding = 'failed' | 'refused' | 'late' | 'forbidden';

/** Only a complete choice asks for availability. The calendar's estimate cannot make the room free. */
export function useNewDates(row: Reservation) {
  const { hotelId, may } = useHotel();
  const navigate = useNavigate();
  const queries = useQueryClient();
  const clock = useClock(confirmByOf(row));
  const rows = useRoomReservations(hotelId, row.roomId);
  const blocked = blockedNights(row, rows ?? [], clock);

  const [days, choose] = useState<StayDays | null>(null);
  const [pending, setPending] = useState<CalendarDate | null>(null);
  const [holding, setHolding] = useState(false);
  const [ending, setEnding] = useState<HoldEnding>();

  const sending = useRef(false);
  const unanswered = useRef<ProposedPeriod>(undefined);
  const here = useRef(true);
  useEffect(() => {
    here.current = true;

    return () => void (here.current = false);
  }, []);

  const { mutateAsync } = useMutation({
    mutationFn: (write: () => Promise<ActionOutcome>) => write(),
    networkMode: 'always',
  });

  const room = useRooms(may('rooms.read') !== false ? hotelId : undefined).data?.find(
    (one) => one.roomId === row.roomId,
  );
  const mayCheck = may('availability.read') !== false;
  const period = { start: days?.arrival.toString() ?? '', end: days?.departure.toString() ?? '' };
  const check = useFreeRooms(days && !pending && mayCheck ? hotelId : undefined, period);
  const checkForbidden = !mayCheck || isForbidden(check.error);
  const free = room?.status !== 'Inactive' && check.data?.some((one) => one.roomId === row.roomId);
  const inactive = room?.status === 'Inactive';

  const readAround = () => {
    void readListsAgain(queries, row.hotelId);
    void queries.invalidateQueries({ queryKey: freeRoomsKey(row.hotelId) });
  };

  const hold = async () => {
    if (!days || pending || sending.current) {
      return;
    }
    sending.current = true;
    setHolding(true);
    setEnding(undefined);
    const chosen: ProposedPeriod = { start: days.arrival.toString(), end: days.departure.toString() };
    const before = unanswered.current;
    const outcome = await mutateAsync(() => proposeDates(row, chosen, before)).catch(
      (): ActionOutcome => ({ kind: 'failed' }),
    );

    if (!here.current) {
      void readAgain(queries, row.hotelId);
      sending.current = false;
      return;
    }

    if (outcome.kind === 'failed') {
      if (outcome.unanswered) {
        unanswered.current = chosen;
        readAround();
      }
      setEnding('failed');
      setHolding(false);
      sending.current = false;
      return;
    }

    unanswered.current = undefined;

    if (outcome.kind === 'forbidden') {
      setEnding('forbidden');
      setHolding(false);
      sending.current = false;
      return;
    }
    if (outcome.kind === 'refused' || outcome.kind === 'late' || outcome.kind === 'expired') {
      if (outcome.kind === 'refused') {
        void queries.invalidateQueries({ queryKey: freeRoomsKey(row.hotelId) });
      }
      setEnding(outcome.kind === 'expired' ? 'failed' : outcome.kind);
      setHolding(false);
      sending.current = false;
      return;
    }

    // Done or changed by somebody: show the reservation panel with the present state.
    let read = true;
    if ((outcome.kind === 'done' || outcome.kind === 'changed') && outcome.present) {
      queries.setQueryData(reservationKey(row.reservationId), outcome.present);
    } else {
      read = await readOne(queries, row.reservationId);
    }
    readAround();
    sending.current = false;
    if (!here.current) {
      return;
    }
    setHolding(false);

    if (outcome.kind === 'changed') {
      if (!read) {
        setEnding('failed');
        return;
      }
      void navigate({
        to: '/reservations/$reservationId',
        params: { reservationId: row.reservationId },
        search: true,
        replace: true,
        resetScroll: false,
        state: { justHeld: { id: row.reservationId, changed: true } } as never,
      });
      return;
    }

    const unreadSince = read
      ? undefined
      : (queries.getQueryState(reservationKey(row.reservationId))?.dataUpdatedAt ?? 0);
    void navigate({
      to: '/reservations/$reservationId',
      params: { reservationId: row.reservationId },
      search: true,
      replace: true,
      resetScroll: false,
      state: { justHeld: { id: row.reservationId, unreadSince } } as never,
    });
  };

  return {
    blocked,
    days,
    pending,
    setPending,
    check,
    checkForbidden,
    inactive,
    holding,
    ending,
    free,
    disabled:
      !days ||
      !!pending ||
      !free ||
      check.isFetching ||
      check.isError ||
      checkForbidden ||
      ending === 'refused' ||
      ending === 'late' ||
      ending === 'forbidden',
    change: (value: StayDays) => {
      setEnding(undefined);
      unanswered.current = undefined;
      choose(value);
    },
    hold: () => void hold(),
  };
}
