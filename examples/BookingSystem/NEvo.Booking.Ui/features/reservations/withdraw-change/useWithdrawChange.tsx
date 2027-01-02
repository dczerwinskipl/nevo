import { useTranslation } from 'react-i18next';

import { useOperation } from '../../../shared/step/useOperation';
import type { Reservation } from '../read-model';
import { useSettleReservationAction, type ReservationStep } from '../reservationStep';
import { withdrawOperation } from './operations';

/** Withdraws a waiting date proposal and keeps the present dates, without reading first (AC7). */
export function useWithdrawChange(reservation: Reservation, stepState: ReservationStep) {
  const { t } = useTranslation();
  const operation = useOperation(withdrawOperation);
  const { settle } = useSettleReservationAction(reservation, stepState);

  return async () => {
    if (operation.running) {
      return;
    }
    const pressed = stepState.press();
    stepState.start('keepPresent');
    const { hotelId, reservationId, version } = reservation;
    const settled = await operation.run({ hotelId, reservationId, version }, 'keepPresent');
    if (!settled) {
      stepState.clearEnding();
      return;
    }
    await settle({
      pressed,
      button: 'keepPresent',
      actionLabel: t('dates.keepPresent'),
      doneMessage: t('dates.kept'),
      answer: settled.answer,
      repeated: settled.repeated,
    });
  };
}
