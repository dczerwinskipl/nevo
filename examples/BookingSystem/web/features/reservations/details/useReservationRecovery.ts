import { useQueryClient } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { freeRoomsKey } from '../../rooms/read-model';
import { useRecovery, type Recoverable } from '../../../shared/step/useRecovery';
import { stepStore } from '../../../shared/step/steps';
import { getReservation, readListsAgain, readOne, reservationKey, type Reservation } from '../read-model';
import { outcomeOf, type ActionOutcome } from '../writeOutcome';
import type { Change, ReserveAgain } from '../api';
import { cancelOperation, confirmOperation, withdrawOperation } from './operations';
import type { PanelAction } from './panelState';
import type { ReservationAction } from './performAction';
import { reserveAgainOperation } from './reserveAgain';

/** Which operations the buttons of the panel send. */
const SENDS: Partial<Record<PanelAction, ReservationAction>> = {
  confirm: 'confirm',
  confirmNew: 'confirm',
  tryConfirm: 'confirm',
  reserveAgain: 'reserveAgain',
  keepPresent: 'withdraw',
  cancel: 'cancel',
};

/**
 * The unfinished operation of the panel of a reservation. `offered`: the buttons the panel has now. `report`: how the
 * panel says a refusal; it is missing where there is no reservation to act on.
 */
export function useReservationRecovery({
  reservation,
  offered = [],
  report,
}: {
  reservation?: Reservation;
  offered?: readonly PanelAction[];
  report?: (button: string, action: ReservationAction, outcome: ActionOutcome) => void;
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

  const one = (action: ReservationAction, button: PanelAction, rest: Recoverable): Recoverable => ({
    ...rest,
    offered: offered.some((each) => SENDS[each] === action),
    failed: (answer) => report?.(button, action, outcomeOf(answer)),
  });

  return useRecovery([
    one('confirm', proposed ? 'confirmNew' : 'confirm', {
      operation: confirmOperation,
      action: t(proposed ? 'dates.confirmNew' : 'reservation.confirm'),
      done: () => t(proposed ? 'dates.confirmed' : 'reservation.confirmedDone'),
      read,
    }),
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
      settled: ({ newReservationId }: Omit<ReserveAgain, 'operationId'>) => {
        stepStore().setNote(`reservation:${newReservationId}/details`, 'held');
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
