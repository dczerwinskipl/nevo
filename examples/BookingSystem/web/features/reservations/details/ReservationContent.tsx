import { getLocalTimeZone, parseDate, today as todayIn } from '@internationalized/date';
import { Alert, Button, Icon, Typography } from '@nevo/ui';
import { useQueryClient } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { User } from 'lucide-react';
import { useEffect, useRef } from 'react';
import { useTranslation } from 'react-i18next';

import { localeOf } from '../../../shared/i18n';
import { useHotel } from '../../../shared/hotel';
import { ActionBar } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { mayReserve } from '../../../shared/rights';
import { freeRoomsKey, useFreeRooms, useRooms } from '../../rooms/read-model';
import { StayView } from '../calendar/StayView';
import {
  confirmByOf,
  stateOf,
  useClock,
  useReadAgainWhenTimeRunsOut,
  useRoomReservations,
  type Reservation,
} from '../read-model';
import { firstArrival } from '../reserve/stayDays';
import { barActionsOf } from './barActions';
import { needsFreeRoom, panelStateOf, type PanelAction, type RoomFree } from './panelState';
import { ReservationFacts } from './ReservationFacts';
import { StateBlock } from './StateBlock';
import { takenNights } from './takenNights';
import { useArrivalAfterReservingAgain } from './useArrivalAfterReservingAgain';
import { useReservationActions } from './useReservationActions';

/** How long after the end of a countdown Availability may still keep its hold. */
const HOLD_ENDS_WITHIN = 1500;

/** A reservation of the chosen hotel: what it is, and what can be done for the guest. */
export function ReservationContent({ reservation, readAt }: { reservation: Reservation; readAt: number }) {
  const { t, i18n } = useTranslation();
  const navigate = useNavigate();
  const { hotelId, may } = useHotel();
  const action = useReservationActions(reservation, readAt);
  const clock = useClock(confirmByOf(reservation));
  // A countdown that the server says is over is over, also when the clock here is behind.
  const now = action.expired === confirmByOf(reservation) ? Math.max(clock, action.expired ?? 0) : clock;
  const queries = useQueryClient();
  useReadAgainWhenTimeRunsOut(hotelId, [confirmByOf(reservation)], () => {
    void queries.invalidateQueries({ queryKey: freeRoomsKey(hotelId) });
  });
  const localToday = todayIn(getLocalTimeZone());
  const utcToday = todayIn('UTC');
  const today = action.late ? reservation.start : utcToday.toString();
  const arrival = parseDate(reservation.start);
  const departure = parseDate(reservation.end);

  const rooms = useRooms(may('rooms.read') !== false ? hotelId : undefined);
  const room = rooms.data?.find((one) => one.roomId === reservation.roomId);
  const outOfUse = room?.status === 'Inactive';

  const asksFree = needsFreeRoom(reservation, { now, today });
  const mayCheck = may('availability.read') !== false;
  const freeRooms = useFreeRooms(asksFree && mayCheck ? hotelId : undefined, {
    start: reservation.start,
    end: reservation.end,
  });
  const listed = !outOfUse && freeRooms.data?.some((one) => one.roomId === reservation.roomId);
  // Availability ends its hold a moment after the time here: an answer of before that can still have the room as taken.
  const tooEarly = !listed && !outOfUse && freeRooms.dataUpdatedAt < (confirmByOf(reservation) ?? 0) + HOLD_ENDS_WITHIN;
  // Somebody was faster: until the reading says so, the room is not the free one it was.
  const free: RoomFree =
    action.notice === 'refused'
      ? 'no'
      : !mayCheck || freeRooms.isError
      ? 'unknown'
      : !freeRooms.data || tooEarly
        ? 'checking'
        : listed
          ? 'yes'
          : 'no';

  const others = useRoomReservations(hotelId, reservation.roomId);
  const taken = takenNights(others ?? [], reservation.reservationId, now);

  const { kind, actions } = panelStateOf(reservation, {
    now,
    today,
    firstArrival: firstArrival(localToday, utcToday).toString(),
    free,
  });
  const state = stateOf(reservation, now);
  const ranOutAt =
    'left' in state && !state.left
      ? new Intl.DateTimeFormat(localeOf(i18n.language), { timeStyle: 'short' }).format(state.confirmBy)
      : undefined;

  const manages = may('reservations.manage') !== false;
  const { unread } = action;
  const offered: PanelAction[] =
    !manages || unread || action.notice === 'forbidden'
      ? []
      : actions.filter((one) => one !== 'newInDates' || mayReserve(may));
  const bar = barActionsOf(offered, {
    t,
    outOfUse,
    onConfirm: (button) => void action.run(button, 'confirm'),
    onReserveAgain: () => void action.run('reserveAgain', 'reserveAgain'),
    onCancel: () => void action.run('cancel', 'cancel'),
    onCheck: () => void freeRooms.refetch(),
    onNewInDates: () =>
      void navigate({
        to: '/reservations/new',
        search: ((search: object) => ({ ...search, arrival: reservation.start, departure: reservation.end })) as never,
        resetScroll: false,
      }),
  });
  const stateBlock = useRef<HTMLDivElement>(null);
  const { oldKept } = useArrivalAfterReservingAgain(reservation.reservationId, stateBlock);
  // "Try again" after an unread action goes away: the state that takes its place gets the focus.
  const readingAfterAll = useRef(false);
  useEffect(() => {
    if (!unread && readingAfterAll.current) {
      readingAfterAll.current = false;
      stateBlock.current?.focus();
    }
  }, [unread]);
  const failure = {
    confirm: ['reservation.confirmFailed', 'reservation.repeatSafe'],
    tryConfirm: ['reservation.confirmFailed', 'reservation.repeatSafe'],
    reserveAgain: ['reservation.reserveFailed', 'reservation.reserveSafe'],
    cancel: ['reservation.cancelFailed', 'reservation.repeatSafe'],
  }[action.failed as 'confirm'];
  const roomName = reservation.roomName ?? t('reservations.noName');

  return (
    <PanelBody
      bar={
        <ActionBar
          actions={bar}
          busy={action.busy}
          message={
            failure && {
              action: action.failed!,
              content: (
                <Alert role="alert" title={t(failure[0]!, { room: roomName })} tone="danger">
                  {t(failure[1]!)}
                </Alert>
              ),
            }
          }
          state={kind}
        />
      }
    >
      <div className="grid grid-cols-[minmax(0,1fr)] gap-4">
        {action.notice === 'changed' ? (
          <Alert role="alert" title={t('reservation.changed')} tone="attention">
            {t('reservation.changedHint')}
          </Alert>
        ) : null}
        {action.notice === 'refused' ? (
          <Alert role="alert" title={t('reservation.reserveRefused')} tone="danger">
            {t('reservation.reserveRefusedHint')}
          </Alert>
        ) : null}
        {action.notice === 'forbidden' ? (
          <Alert role="alert" title={t('noLongerAllowed.title')} tone="danger">
            {t('noLongerAllowed.hint')}
          </Alert>
        ) : null}
        {oldKept ? <Alert role="alert" title={t('reservation.oldKept')} tone="attention" /> : null}

        <div className="grid gap-1">
          <div className="flex items-start justify-between gap-3">
            <Typography as="h3" className="m-0 min-w-0 break-words text-content-primary" variant="title-lg">
              {roomName}
            </Typography>
            {room ? (
              <span className="flex shrink-0 items-center gap-1 text-content-secondary">
                <Icon decorative name={User} />
                <Typography aria-hidden as="span" className="tabular-nums" variant="body-md">
                  {room.capacity}
                </Typography>
                <span className="sr-only">{t('reservations.forPeople', { count: room.capacity })}</span>
              </span>
            ) : null}
          </div>
          {unread ? (
            <div data-panel-state>
              <Alert
                actions={
                  <Button
                    onClick={() => {
                      readingAfterAll.current = true;
                      action.readAfterAll();
                    }}
                    size="sm"
                    variant="secondary"
                  >
                    {t('retry')}
                  </Button>
                }
                role="alert"
                title={t('done.unread')}
                tone="attention"
              />
            </div>
          ) : (
            <StateBlock kind={kind} outOfUse={outOfUse} ranOutAt={ranOutAt} ref={stateBlock} />
          )}
        </div>

        <ReservationFacts
          arrival={arrival}
          deadline={!unread && 'left' in state && state.left && kind === 'unconfirmed' ? state : undefined}
          departure={departure}
          today={localToday}
        />

        <StayView
          labels={{
            calendar: t('reservations.calendar'),
            earlier: t('reservations.earlierWeeks'),
            later: t('reservations.laterWeeks'),
            today: t('days.today'),
            takenKey: t('reservation.takenKey'),
            presentDay: (day) => t('reservation.presentDay', { day }),
            takenDay: (day) => t('reservation.takenDay', { day }),
          }}
          locale={localeOf(i18n.language)}
          stay={{ arrival, departure }}
          taken={taken}
          today={localToday}
        />
      </div>
    </PanelBody>
  );
}
