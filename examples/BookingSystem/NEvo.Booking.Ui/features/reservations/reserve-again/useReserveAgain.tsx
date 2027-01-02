import { useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { sayChangedSince } from '../../../shared/step/operation';
import { useOperation } from '../../../shared/step/useOperation';
import { useStepStore } from '../../../shared/step/useStep';
import { getReservation, type Reservation } from '../read-model';
import { noteArrival, useSettleReservationAction, type ReservationStep } from '../reservationStep';
import { reserveAgainOperation } from './operations';

/**
 * "Reserve again": sends one hotel-scoped command with a generated new reservation id, then opens the new reservation
 * (S4, K6). On replay, compares the answered version with the fresh read to detect intervening changes (N4).
 */
export function useReserveAgain(reservation: Reservation, stepState: ReservationStep) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const store = useStepStore();
  const operation = useOperation(reserveAgainOperation);
  const { settle, readAround, readAll } = useSettleReservationAction(reservation, stepState);

  return async () => {
    if (operation.running) {
      return;
    }
    const pressed = stepState.press();
    stepState.start('reserveAgain');
    const { hotelId, reservationId, version } = reservation;
    const settled = await operation.run(
      { hotelId, reservationId, newReservationId: crypto.randomUUID(), version },
      'reserveAgain',
    );
    if (!settled) {
      stepState.clearEnding();
      return;
    }
    if (settled.answer.kind !== 'done') {
      await settle({
        pressed,
        button: 'reserveAgain',
        actionLabel: t('reservation.reserveAgain'),
        answer: settled.answer,
        repeated: settled.repeated,
      });
      return;
    }

    if (pressed.left()) {
      void readAll(hotelId);
      return;
    }

    readAround();
    const { newReservationId } = settled.contents;
    const newStep = `reservation:${newReservationId}/details`;
    if (settled.repeated) {
      const made = await getReservation(newReservationId).catch(() => undefined);
      if (pressed.left()) {
        void readAll(hotelId);
        return;
      }
      sayChangedSince(newStep, t('reservation.reserveAgain'), settled.answer.version, made?.version);
    }
    store.setNote(newStep, 'held');
    stepState.clearEnding();
    noteArrival(store, newReservationId, {});
    void navigate({
      to: '/reservations/$reservationId',
      params: { reservationId: newReservationId },
      search: true,
      replace: true,
      resetScroll: false,
    });
  };
}
