import { useQueryClient } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import type { Answer } from '../../../shared/api/answer';
import { useFailureHotel } from '../../../shared/hotel';
import { Translated, type LeftFailure } from '../../../shared/panel/failures';
import { stepStore } from '../../../shared/step/steps';
import { useRecovery, type Recoverable } from '../../../shared/step/useRecovery';
import { freeRoomsKey } from '../../rooms/read-model';
import type { Change, ReserveAgain } from '../api';
import { cancelOperation } from '../cancel/operations';
import { holdDatesOperation } from '../change-dates/operations';
import { confirmNewOperation, confirmOperation } from '../confirm/operations';
import { getReservation, useAfterReservationChange, type Reservation } from '../read-model';
import { reserveAgainOperation } from '../reserve-again/operations';
import { FAILED_TITLES, noteArrival } from '../reservationStep';
import { StaySubject } from '../StaySubject';
import { withdrawOperation } from '../withdraw-change/operations';
import type { PanelAction } from './panelState';

type ReservationOperationKind = 'confirm' | 'confirmNew' | 'reserveAgain' | 'cancel' | 'withdraw';

/** Which operation a button of the panel sends. `proposed`: new dates wait, and "Try to confirm" is about them. */
function sends(button: PanelAction, proposed: boolean): ReservationOperationKind | undefined {
  switch (button) {
    case 'confirm':
    case 'confirmNew':
    case 'reserveAgain':
    case 'cancel':
      return button;
    case 'tryConfirm':
      return proposed ? 'confirmNew' : 'confirm';
    case 'keepPresent':
      return 'withdraw';
  }
}

/**
 * The unfinished operation of the panel of a reservation. `offered`: the buttons the panel has now. `pressing` and
 * `failed`: what the panel says itself, a press under way and the button with a message about its failure. `report`: how
 * the panel says a refusal; it is missing where there is no reservation to act on. `dates`: also new dates that were not
 * answered, where the step that sends them is not shown.
 */
export function useReservationRecovery({
  reservation,
  offered = [],
  pressing = false,
  failed,
  report,
  dates = false,
}: {
  reservation?: Reservation;
  offered?: readonly PanelAction[];
  pressing?: boolean;
  failed?: string;
  report?: (button: string, actionLabel: string, answer: Answer) => void;
  dates?: boolean;
}) {
  const { t } = useTranslation();
  const queries = useQueryClient();
  const navigate = useNavigate();
  const { readOne, readLists, version } = useAfterReservationChange();
  const proposed = Boolean(reservation?.proposal);

  const readAround = (hotelId: string) => {
    void readLists(hotelId);
    void queries.invalidateQueries({ queryKey: freeRoomsKey(hotelId) });
  };
  const read = async ({ hotelId, reservationId }: Omit<Change, 'operationId'>) => {
    const found = await readOne(reservationId);
    readAround(hotelId);

    return found ? version(reservationId) : undefined;
  };

  const failureHotel = useFailureHotel();
  /** Where the reservation cannot be read, only that it is a reservation is known of it. */
  const lostOf = (title: string, hotelId: string): LeftFailure => ({
    title: <Translated id={title} values={{ room: reservation?.roomName ?? '' }} />,
    subject: reservation ? (
      <StaySubject end={reservation.end} room={reservation.roomName} start={reservation.start} />
    ) : (
      t('reservations.one')
    ),
    hotel: failureHotel(hotelId),
  });

  const one = (
    kind: ReservationOperationKind,
    button: PanelAction,
    rest: Omit<Recoverable, 'lost'>,
  ): Recoverable => ({
    ...rest,
    lost: ({ hotelId }: { hotelId: string }) => lostOf(FAILED_TITLES[button]!, hotelId),
    told: pressing || offered.some((each) => each === failed && sends(each, proposed) === kind),
    failed: report && ((answer) => report(button, rest.action, answer)),
  });

  return useRecovery([
    one('confirm', 'confirm', {
      operation: confirmOperation,
      action: t('reservation.confirm'),
      done: () => t('reservation.confirmedDone'),
      read,
    }),
    one('confirmNew', 'confirmNew', {
      operation: confirmNewOperation,
      action: t('dates.confirmNew'),
      done: () => t('dates.confirmed'),
      read,
    }),
    ...(dates
      ? [
          {
            operation: holdDatesOperation,
            action: t('dates.hold'),
            read,
            lost: ({ hotelId }: { hotelId: string }) => lostOf('dates.failed', hotelId),
          },
        ]
      : []),
    one('cancel', 'cancel', {
      operation: cancelOperation,
      action: t('reservation.cancel'),
      done: () => t('reservation.cancelledDone'),
      read,
    }),
    one('withdraw', 'keepPresent', {
      operation: withdrawOperation,
      action: t('dates.keepPresent'),
      done: () => t('dates.kept'),
      read,
    }),
    one('reserveAgain', 'reserveAgain', {
      operation: reserveAgainOperation,
      action: t('reservation.reserveAgain'),
      // The version of the answer is the one of the new reservation.
      read: async ({ hotelId, newReservationId }: Omit<ReserveAgain, 'operationId'>) => {
        readAround(hotelId);

        return getReservation(newReservationId).then(
          (made) => made.version,
          () => undefined,
        );
      },
      settled: ({ newReservationId }: Omit<ReserveAgain, 'operationId'>, outcome) => {
        const store = stepStore();
        const newStep = `reservation:${newReservationId}/details`;
        store.setNote(newStep, 'held');
        // Said where the user is taken (N4, K6).
        if (outcome === 'changed') {
          store.say(newStep, { action: t('reservation.reserveAgain'), kind: 'changed' });
        }
        noteArrival(store, newReservationId, {});
        void navigate({
          to: '/reservations/$reservationId',
          params: { reservationId: newReservationId },
          search: true,
          replace: true,
          resetScroll: false,
        });
      },
    }),
  ]);
}
