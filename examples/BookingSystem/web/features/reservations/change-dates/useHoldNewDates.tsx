import { useQueryClient } from '@tanstack/react-query';
import { useCallback, useEffect } from 'react';
import { useTranslation } from 'react-i18next';

import type { Answer } from '../../../shared/api/answer';
import { useFailureHotel } from '../../../shared/hotel';
import { Translated, useFailures, type LeftFailure } from '../../../shared/panel/failures';
import { sayChangedSince } from '../../../shared/step/operation';
import { useOperation } from '../../../shared/step/useOperation';
import { useStep, useStepStore } from '../../../shared/step/useStep';
import { useStepOutcome } from '../../../shared/step/useStepOutcome';
import { freeRoomsKey } from '../../rooms/read-model';
import {
  confirmByOf,
  useAfterReservationChange,
  useReadAgainWhenTimeRunsOut,
  type Reservation,
} from '../read-model';
import { refusalOf } from '../reservationRefusal';
import { StaySubject } from '../StaySubject';
import { holdDatesOperation } from './operations';
import { useReturnToReservation } from './useReturnToReservation';

export interface ProposedPeriod {
  start: string;
  end: string;
}

export type HoldEndingKind = 'failed' | 'refused' | 'late' | 'forbidden' | 'expired';

interface HoldEnding {
  kind: HoldEndingKind;
  period: ProposedPeriod;
}

interface DatesStepOutcome {
  seenVersion?: string;
  changed: boolean;
  ending?: HoldEnding;
  expired: boolean;
}

const EMPTY: DatesStepOutcome = { changed: false, expired: false };

const samePeriod = (a: ProposedPeriod | undefined, b: ProposedPeriod | undefined) =>
  a !== undefined && b !== undefined && a.start === b.start && a.end === b.end;

/**
 * Holds the chosen days as new dates of the reservation the user sees, using the step store for running state,
 * unfinished operation replay, and version-based change detection (N6, K8, AC7). Never reads before sending.
 */
export function useHoldNewDates(row: Reservation, changedBefore: boolean) {
  const queries = useQueryClient();
  const { t } = useTranslation();
  const { tell } = useFailures();
  const failureHotel = useFailureHotel();
  const step = useStep();
  const store = useStepStore();
  const operation = useOperation(holdDatesOperation);
  const outcome = useStepOutcome<DatesStepOutcome>(EMPTY);
  const { readOne, readLists, readAll, version, updatedAt } = useAfterReservationChange();
  const { leave, isLeaving } = useReturnToReservation(row.reservationId);

  const busy = outcome.busy === 'hold';
  const versionChanged = outcome.state.seenVersion !== undefined && outcome.state.seenVersion !== row.version;
  const changed = outcome.state.changed || changedBefore || (!busy && versionChanged);

  const checkAgain = useCallback(() => {
    void queries.invalidateQueries({ queryKey: freeRoomsKey(row.hotelId) });
  }, [queries, row.hotelId]);

  const readAround = useCallback(() => {
    void readLists(row.hotelId);
    checkAgain();
  }, [readLists, row.hotelId, checkAgain]);

  const seenVersion = outcome.state.seenVersion;
  // Track the reservation version in the step store; when somebody else changes it, follow and refresh free rooms.
  useEffect(() => {
    if (busy || store.isLeft(step) || row.version === undefined) {
      return;
    }
    const current = (store.outcome(step) as DatesStepOutcome | undefined) ?? EMPTY;
    if (current.seenVersion === undefined) {
      store.setOutcome(step, { ...current, seenVersion: row.version, changed: current.changed || changedBefore });
      if (changedBefore) {
        readAround();
      }
      return;
    }
    if (current.seenVersion !== row.version) {
      store.setOutcome(step, { seenVersion: row.version, changed: true, ending: undefined, expired: false });
      readAround();
    }
  }, [busy, changedBefore, readAround, row.version, seenVersion, step, store]);

  useReadAgainWhenTimeRunsOut(row.hotelId, [confirmByOf(row)], checkAgain);

  const hold = async (sent: ProposedPeriod) => {
    if (operation.running || isLeaving()) {
      return;
    }
    const pressed = outcome.press();
    outcome.update((prev) => ({ ...prev, ending: undefined }));
    const failure: LeftFailure = {
      title: <Translated id="dates.failed" />,
      subject: <StaySubject end={row.end} room={row.roomName} start={row.start} />,
      hotel: failureHotel(row.hotelId),
    };
    const settled = await operation.run(
      { hotelId: row.hotelId, reservationId: row.reservationId, version: row.version, ...sent },
      'hold',
    );
    if (!settled) {
      return;
    }
    const kind = refusalOf(settled.answer);
    const repeatedVersion = settled.repeated && settled.answer.kind === 'done' ? settled.answer.version : undefined;

    if (pressed.left()) {
      void readAll(row.hotelId);
      if (kind !== 'done') {
        tell(failure);
      }
      return;
    }

    if (kind === 'failed') {
      // Refresh the lists so a hold whose answer was lost appears in "Waiting", without invalidating free rooms.
      void readLists(row.hotelId);
      outcome.update((prev) => ({ ...prev, ending: { kind: 'failed', period: sent } }));
      return;
    }

    if (kind === 'forbidden') {
      store.forget(step);
      outcome.update((prev) => ({ ...prev, ending: { kind: 'forbidden', period: sent } }));
      return;
    }

    if (kind === 'refused' || kind === 'late' || kind === 'expired') {
      if (kind === 'refused') {
        checkAgain();
      }
      outcome.update((prev) => ({
        ...prev,
        expired: kind === 'expired' ? true : prev.expired,
        ending: { kind, period: sent },
      }));
      return;
    }

    // Done or changed (conflict / gone / cancelled / not-waiting): read the present state.
    const read = await readOne(row.reservationId);
    readAround();
    if (pressed.left()) {
      if (kind !== 'done') {
        tell(failure);
      }
      return;
    }

    if (kind === 'changed') {
      if (!read) {
        outcome.update((prev) => ({ ...prev, ending: { kind: 'failed', period: sent } }));
        return;
      }
      // The step stays open with the chosen days and waits for a new confirmation (N6, K8).
      const presentVersion = version(row.reservationId) ?? row.version;
      outcome.update(() => ({ seenVersion: presentVersion, changed: true, ending: undefined, expired: false }));
      return;
    }

    // Done: clear the kept days and go back to the reservation.
    store.setDraft(step, undefined);
    const unreadSince = read ? undefined : updatedAt(row.reservationId);
    if (read) {
      sayChangedSince(`reservation:${row.reservationId}/details`, t('dates.hold'), repeatedVersion, version(row.reservationId));
    }
    leave({ unreadSince });
  };

  /** The present version, for a hold that "Try again" found done. */
  const read = async () => {
    const found = await readOne(row.reservationId);
    readAround();

    return found ? version(row.reservationId) : undefined;
  };

  /** Reports a refusal that "Try again" in RecoveryNotice received, as after a press of the button. */
  const report = (answer: Answer, period: ProposedPeriod) => {
    const kind = refusalOf(answer);
    if (kind === 'done') {
      return;
    }
    if (kind === 'forbidden') {
      store.forget(step);
    }
    if (kind === 'changed') {
      outcome.update((prev) => ({ ...prev, changed: true, ending: undefined }));
      void readOne(row.reservationId);
    } else {
      outcome.update((prev) => ({
        ...prev,
        expired: kind === 'expired' ? true : prev.expired,
        ending: { kind, period },
      }));
    }
    readAround();
  };

  const unanswered = operation.unfinished;

  return {
    read,
    report,
    /** A hold is done: back to the reservation. */
    done: () => leave({}),
    changed,
    busy,
    expired: outcome.state.expired,
    endingFor: (period: ProposedPeriod | undefined) =>
      outcome.state.ending && samePeriod(outcome.state.ending.period, period) ? outcome.state.ending.kind : undefined,
    isUnanswered: (period: ProposedPeriod | undefined) => samePeriod(unanswered, period),
    clear: () => outcome.update((prev) => (prev.ending ? { ...prev, ending: undefined } : prev)),
    hold: (period: ProposedPeriod) => void hold(period),
  };
}
