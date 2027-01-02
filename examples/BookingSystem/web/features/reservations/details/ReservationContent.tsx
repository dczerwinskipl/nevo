import { getLocalTimeZone, parseDate, today as todayIn } from '@internationalized/date';
import { Alert, Icon, Typography } from '@nevo/ui';
import { useNavigate } from '@tanstack/react-router';
import { User } from 'lucide-react';
import { useEffect, useRef } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel } from '../../../shared/hotel';
import { localeOf } from '../../../shared/i18n';
import { ActionBar } from '../../../shared/panel/ActionBar';
import { PanelBody } from '../../../shared/panel/PanelBody';
import { mayReserve } from '../../../shared/rights';
import { RightsOrRecovery } from '../../../shared/step/RightsOrRecovery';
import { useRooms } from '../../rooms/read-model';
import { firstArrival } from '../arrivalDays';
import { StayView } from '../calendar/StayView';
import { useCancel } from '../cancel/useCancel';
import { useConfirm } from '../confirm/useConfirm';
import { passedMoment } from '../dayText';
import { ProposalFacts } from '../ProposalFacts';
import { confirmByOf, stateOf, useClock, useRoomReservations, type Reservation } from '../read-model';
import { useReserveAgain } from '../reserve-again/useReserveAgain';
import { FAILED_TITLES, useReservationStep, useSettleReservationAction } from '../reservationStep';
import { takenNights } from '../takenNights';
import { useWithdrawChange } from '../withdraw-change/useWithdrawChange';
import { barActionsOf } from './barActions';
import { panelStateOf, type PanelAction } from './panelState';
import { ReservationFacts } from './ReservationFacts';
import { StateBlock } from './StateBlock';
import { UnreadState } from './UnreadState';
import { useReservationRecovery } from './useReservationRecovery';
import { useRoomStillFree } from './useRoomStillFree';

/** A reservation of the chosen hotel: what it is, and what can be done for the guest. */
export function ReservationContent({
  reservation,
  readAt,
  takesFocus,
}: {
  reservation: Reservation;
  readAt: number;
  /** Whether the arrival moves the focus to the state. */
  takesFocus: boolean;
}) {
  const { t, i18n } = useTranslation();
  const navigate = useNavigate();
  const { hotelId, may, readRightsAgain } = useHotel();
  const stateBlock = useRef<HTMLDivElement>(null);
  const stepState = useReservationStep();
  const { reportFailure, readAround, readOne } = useSettleReservationAction(reservation, stepState);
  const confirm = useConfirm(reservation, stepState);
  const cancel = useCancel(reservation, stepState);
  const withdraw = useWithdrawChange(reservation, stepState);
  const reserveAgain = useReserveAgain(reservation, stepState);

  const shouldFocus = takesFocus && stepState.arrived?.focus === true;
  useEffect(() => {
    if (!shouldFocus) {
      return;
    }
    // After the panel has opened and Nevo UI has tried its own focus.
    const timer = setTimeout(() => {
      stateBlock.current?.focus();
      stepState.clearArrivalFocus();
    }, 300);

    return () => clearTimeout(timer);
  }, [shouldFocus, stepState]);

  const ending = stepState.ending;
  const unread = ending?.kind === 'unread' && ending.since === readAt;
  const failedButton = ending?.kind === 'failed' ? ending.button : undefined;
  const notice =
    ending?.kind === 'changed' || ending?.kind === 'forbidden' || ending?.kind === 'refused' ? ending.kind : undefined;
  const expiredAt =
    stepState.said.expired?.confirmBy === confirmByOf(reservation) ? stepState.said.expired?.at : undefined;
  const late = stepState.said.late === true;

  const clock = useClock(confirmByOf(reservation));
  // A countdown that the server says is over is over, also when the clock here is behind.
  const now = expiredAt === undefined ? clock : Math.max(clock, confirmByOf(reservation) ?? 0);
  const localToday = todayIn(getLocalTimeZone());
  const utcToday = todayIn('UTC');
  const today = late ? reservation.start : utcToday.toString();
  const arrival = parseDate(reservation.start);
  const departure = parseDate(reservation.end);

  const rooms = useRooms(may('rooms.read') !== false ? hotelId : undefined);
  const room = rooms.data?.find((one) => one.roomId === reservation.roomId);
  const outOfUse = room?.status === 'Inactive';
  const { free, checkAgain } = useRoomStillFree(reservation, {
    now,
    today,
    outOfUse,
    refused: notice === 'refused',
    expiredAt,
  });

  const others = useRoomReservations(hotelId, reservation.roomId);
  const taken = takenNights(others ?? [], reservation.reservationId, now);

  const { kind, actions } = panelStateOf(reservation, {
    now,
    today,
    firstArrival: firstArrival(localToday, utcToday).toString(),
    free,
    confirmRefused: expiredAt !== undefined,
  });
  const state = stateOf(reservation, now);
  const proposed = reservation.proposal;
  // The day is told by the clock here, also when the server said before it that the time is over.
  const ranOut =
    'left' in state && !state.left ? passedMoment(state.confirmBy, clock, localeOf(i18n.language)) : undefined;

  // An unknown right is neither given nor missing (N8): wait for rights before offering actions or "Try again".
  const rightsUnknown = may('reservations.read') === undefined || may('reservations.manage') === undefined;
  const manages = may('reservations.manage') === true;
  const offered: PanelAction[] =
    !manages || rightsUnknown || unread || notice === 'forbidden'
      ? []
      : actions.filter((one) => one !== 'newInDates' || mayReserve(may));
  const bar = barActionsOf(offered, {
    t,
    outOfUse,
    checking: kind === 'newDatesRanOutChecking',
    onConfirm: (button) => void confirm(button),
    onReserveAgain: () => void reserveAgain(),
    onDates: () =>
      void navigate({
        to: '/reservations/$reservationId/dates',
        params: { reservationId: reservation.reservationId },
        search: true,
        resetScroll: false,
        state: { fromPanel: reservation.reservationId },
      }),
    onKeepPresent: () => void withdraw(),
    onCancel: () => void cancel(),
    onCheck: checkAgain,
    onNewInDates: () =>
      void navigate({
        to: '/reservations/new',
        search: (search: object) => ({ ...search, arrival: reservation.start, departure: reservation.end }),
        resetScroll: false,
      }),
  });
  const recovery = useReservationRecovery({
    reservation,
    offered,
    pressing: stepState.busy !== undefined,
    failed: failedButton,
    report: reportFailure,
  });
  const hint = failedButton === 'reserveAgain' ? 'reservation.reserveSafe' : 'reservation.repeatSafe';
  const roomName = reservation.roomName ?? t('reservations.noName');

  const readAfterAll = () => {
    void readOne(reservation.reservationId);
    readAround();
  };

  return (
    <PanelBody
      bar={
        <ActionBar
          actions={bar}
          // One operation of a step at a time.
          busy={stepState.busy ?? (recovery.running ? 'recovery' : undefined)}
          message={
            failedButton && FAILED_TITLES[failedButton]
              ? {
                  action: failedButton,
                  content: (
                    <Alert
                      role="alert"
                      title={t(FAILED_TITLES[failedButton], { room: roomName })}
                      tone="danger"
                    >
                      {t(hint)}
                    </Alert>
                  ),
                }
              : undefined
          }
          state={kind}
        />
      }
    >
      <div className="grid grid-cols-[minmax(0,1fr)] gap-4">
        <RightsOrRecovery
          failedTitle={t('reservations.failed')}
          recovery={recovery}
          retryRights={readRightsAgain}
          rightsUnknown={rightsUnknown}
        />
        {notice === 'changed' ? (
          <Alert role="alert" title={t('reservation.changed')} tone="attention">
            {t('reservation.changedHint')}
          </Alert>
        ) : null}
        {notice === 'refused' ? (
          <Alert role="alert" title={t('reservation.reserveRefused')} tone="danger">
            {t('reservation.reserveRefusedHint')}
          </Alert>
        ) : null}
        {notice === 'forbidden' ? (
          <Alert role="alert" title={t('noLongerAllowed.title')} tone="danger">
            {t('noLongerAllowed.hint')}
          </Alert>
        ) : null}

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
            <UnreadState onRetry={readAfterAll} />
          ) : (
            <StateBlock kind={kind} outOfUse={outOfUse} ranOut={ranOut} ref={stateBlock} />
          )}
        </div>

        {proposed && state.kind === 'newDates' ? (
          <ProposalFacts row={reservation} state={state} today={localToday} />
        ) : (
          <ReservationFacts
            arrival={arrival}
            deadline={!unread && 'left' in state && state.left && kind === 'unconfirmed' ? state : undefined}
            departure={departure}
            today={localToday}
          />
        )}

        <StayView
          proposed={proposed ? { arrival: parseDate(proposed.start), departure: parseDate(proposed.end) } : undefined}
          labels={{
            calendar: t('reservations.calendar'),
            earlier: t('reservations.earlierWeeks'),
            later: t('reservations.laterWeeks'),
            today: t('days.today'),
            presentKey: t('dates.present'),
            newKey: t('dates.new'),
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
