import { useQueryClient } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { useFailureHotel } from '../../../shared/hotel';
import { Translated, type LeftFailure } from '../../../shared/panel/failures';

import { freeRoomsKey } from '../../rooms/read-model';
import { useRecovery, type Recoverable } from '../../../shared/step/useRecovery';
import { stepStore } from '../../../shared/step/steps';
import { getReservation, readListsAgain, readOne, reservationKey, type Reservation } from '../read-model';
import { StaySubject } from '../StaySubject';
import { outcomeOf, type ActionOutcome } from '../writeOutcome';
import type { Change, ReserveAgain } from '../api';
import { holdDatesOperation } from '../change-dates/operations';
import { cancelOperation, confirmNewOperation, confirmOperation, withdrawOperation } from './operations';
import type { PanelAction } from './panelState';
import { FAILED_TITLES } from './actionFailure';
import type { ReservationAction } from './performAction';
import { reserveAgainOperation } from './reserveAgain';

/** Which operation a button of the panel sends. `proposed`: new dates wait, and "Try to confirm" is about them. */
function sends(button: PanelAction, proposed: boolean): ReservationAction | undefined {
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
  report?: (button: string, action: ReservationAction, outcome: ActionOutcome) => void;
  dates?: boolean;
}) {
  const { t } = useTranslation();
  const queries = useQueryClient();
  const navigate = useNavigate();
  const proposed = Boolean(reservation?.proposal);

  const readAround = (hotelId: string) => {
    void readListsAgain(queries, hotelId);
    void queries.invalidateQueries({ queryKey: freeRoomsKey(hotelId) });
  };
  const read = async ({ hotelId, reservationId }: Omit<Change, 'operationId'>) => {
    const found = await readOne(queries, reservationId);
    readAround(hotelId);

    return found ? queries.getQueryData<Reservation>(reservationKey(reservationId))?.version : undefined;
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

  const one = (action: ReservationAction, button: PanelAction, rest: Omit<Recoverable, 'lost'>): Recoverable => ({
    ...rest,
    lost: ({ hotelId }: { hotelId: string }) => lostOf(FAILED_TITLES[button]!, hotelId),
    told: pressing || offered.some((each) => each === failed && sends(each, proposed) === action),
    failed: report && ((answer) => report(button, action, outcomeOf(answer))),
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
        const newStep = `reservation:${newReservationId}/details`;
        stepStore().setNote(newStep, 'held');
        // Said where the user is taken (N4, K6).
        if (outcome === 'changed') {
          stepStore().say(newStep, { action: t('reservation.reserveAgain'), kind: 'changed' });
        }
        void navigate({
          to: '/reservations/$reservationId',
          params: { reservationId: newReservationId },
          search: true,
          replace: true,
          resetScroll: false,
          state: { justHeld: { id: newReservationId } },
        });
      },
    }),
  ]);
}
