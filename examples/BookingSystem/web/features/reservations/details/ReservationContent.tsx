import { getLocalTimeZone, parseDate, today as todayIn } from '@internationalized/date';
import { Alert, Icon, Typography } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { User } from 'lucide-react';
import { useRef } from 'react';
import { useTranslation } from 'react-i18next';

import { localeOf } from '../../../shared/i18n';
import { useHotel } from '../../../shared/hotel';
import { ActionBar } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { mayReserve } from '../../../shared/rights';
import { useRooms } from '../../rooms/read-model';
import { StayView } from '../calendar/StayView';
import { firstArrival } from '../arrivalDays';
import { confirmByOf, stateOf, useClock, useRoomReservations, type Reservation } from '../read-model';
import { barActionsOf } from './barActions';
import { OldKeptAlert } from './OldKeptAlert';
import { panelStateOf, type PanelAction } from './panelState';
import { ReservationFacts } from './ReservationFacts';
import { StateBlock } from './StateBlock';
import { takenNights } from './takenNights';
import { UnreadState } from './UnreadState';
import { useArrivalAfterReservingAgain } from './useArrivalAfterReservingAgain';
import { useReservationActions } from './useReservationActions';
import { useRoomStillFree } from './useRoomStillFree';

/** A reservation of the chosen hotel: what it is, and what can be done for the guest. */
export function ReservationContent({ reservation, readAt }: { reservation: Reservation; readAt: number }) {
  const { t, i18n } = useTranslation();
  const navigate = useNavigate();
  const { hotelId, may } = useHotel();
  const stateBlock = useRef<HTMLDivElement>(null);
  const action = useReservationActions(reservation, readAt, stateBlock);
  const clock = useClock(confirmByOf(reservation));
  // A countdown that the server says is over is over, also when the clock here is behind.
  const now = action.expiredAt === undefined ? clock : Math.max(clock, confirmByOf(reservation) ?? 0);
  const localToday = todayIn(getLocalTimeZone());
  const utcToday = todayIn('UTC');
  const today = action.late ? reservation.start : utcToday.toString();
  const arrival = parseDate(reservation.start);
  const departure = parseDate(reservation.end);

  const rooms = useRooms(may('rooms.read') !== false ? hotelId : undefined);
  const room = rooms.data?.find((one) => one.roomId === reservation.roomId);
  const outOfUse = room?.status === 'Inactive';
  const { free, checkAgain } = useRoomStillFree(reservation, {
    now,
    today,
    outOfUse,
    refused: action.notice === 'refused',
    expiredAt: action.expiredAt,
  });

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
    onCheck: checkAgain,
    onNewInDates: () =>
      void navigate({
        to: '/reservations/new',
        search: ((search: object) => ({ ...search, arrival: reservation.start, departure: reservation.end })) as never,
        resetScroll: false,
      }),
  });
  const { oldKept } = useArrivalAfterReservingAgain(reservation.reservationId, stateBlock);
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
        {oldKept ? <OldKeptAlert /> : null}

        <div className="grid grid-cols-[minmax(0,1fr)] gap-1">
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
            <UnreadState onRetry={action.readAfterAll} />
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
