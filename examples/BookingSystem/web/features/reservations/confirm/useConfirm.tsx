import { useTranslation } from 'react-i18next';

import { useOperation } from '../../../shared/step/useOperation';
import type { Reservation } from '../read-model';
import { useSettleReservationAction, type ReservationStep } from '../reservationStep';
import { confirmNewOperation, confirmOperation } from './operations';

/** Confirms an unconfirmed reservation or a waiting date proposal, sending its version without reading first (AC7). */
export function useConfirm(reservation: Reservation, stepState: ReservationStep) {
  const { t } = useTranslation();
  const confirmOp = useOperation(confirmOperation);
  const confirmNewOp = useOperation(confirmNewOperation);
  const { settle } = useSettleReservationAction(reservation, stepState);

  return async (button: string) => {
    const proposed = Boolean(reservation.proposal);
    const operation = proposed ? confirmNewOp : confirmOp;
    if (operation.running) {
      return;
    }
    const pressed = stepState.press();
    stepState.start(button);
    const { hotelId, reservationId, version } = reservation;
    const settled = await operation.run({ hotelId, reservationId, version }, button);
    if (!settled) {
      stepState.clearEnding();
      return;
    }
    await settle({
      pressed,
      button,
      actionLabel: t(proposed ? 'dates.confirmNew' : 'reservation.confirm'),
      doneMessage: t(proposed ? 'dates.confirmed' : 'reservation.confirmedDone'),
      answer: settled.answer,
      repeated: settled.repeated,
    });
  };
}
