import { useTranslation } from 'react-i18next';

import { useOperation } from '../../../shared/step/useOperation';
import type { Reservation } from '../read-model';
import { useSettleReservationAction, type ReservationStep } from '../reservationStep';
import { cancelOperation } from './operations';

/** Cancels a reservation, sending its version without reading first (AC7). */
export function useCancel(reservation: Reservation, stepState: ReservationStep) {
  const { t } = useTranslation();
  const operation = useOperation(cancelOperation);
  const { settle } = useSettleReservationAction(reservation, stepState);

  return async () => {
    if (operation.running) {
      return;
    }
    const pressed = stepState.press();
    stepState.start('cancel');
    const { hotelId, reservationId, version } = reservation;
    const settled = await operation.run({ hotelId, reservationId, version }, 'cancel');
    if (!settled) {
      stepState.clearEnding();
      return;
    }
    await settle({
      pressed,
      button: 'cancel',
      actionLabel: t('reservation.cancel'),
      doneMessage: t('reservation.cancelledDone'),
      answer: settled.answer,
      repeated: settled.repeated,
    });
  };
}
