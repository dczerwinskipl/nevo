import { useQueryClient } from '@tanstack/react-query';
import { useCallback, useEffect, useState } from 'react';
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
  busy: boolean;
  seenVersion?: string;
  changed: boolean;
  ending?: HoldEnding;
  expired: boolean;
}

const EMPTY: DatesStepOutcome = { busy: false, changed: false, expired: false };

const samePeriod = (a: ProposedPeriod | undefined, b: ProposedPeriod | undefined) =>
  a !== undefined && b !== undefined && a.start === b.start && a.end === b.end;

/**
 * Holds the chosen days as new dates of the reservation the user sees, using the step store for running state,
 * unfinished operation replay, and version-based change detection (N6, K8, AC7). Never reads before sending.
 * Keeps `busy` and freezes `shown` until the post-write read finishes or the step is left so the user's own proposal
 * is never announced as a colleague's change and a second press cannot send another write.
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

  // Once the step is left (including while a phone slides it out), keep showing the reservation it had.
  const [visit] = useState(() => store.visit(step));
  const [leaving, setLeaving] = useState(false);
  const left = store.isLeft(step) || store.visit(step) !== visit;
  const busy = outcome.state.busy || outcome.busy === 'hold';
  const recovering = store.said(step)?.kind === 'running';
  const holding = busy || recovering || left || leaving;

  // Freeze the displayed reservation while a hold or recovery read is in flight so the user's own proposal
  // is not briefly announced as "New dates cannot be sent now" before navigating back.
  const [shown, setShown] = useState(row);
  if (!holding && shown !== row) {
    setShown(row);
  }

  const versionChanged = outcome.state.seenVersion !== undefined && outcome.state.seenVersion !== shown.version;
  const changed = outcome.state.changed || changedBefore || (!holding && versionChanged);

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
    if (holding || store.isLeft(step) || row.version === undefined) {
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
      store.setOutcome(step, { busy: false, seenVersion: row.version, changed: true, ending: undefined, expired: false });
      readAround();
    }
  }, [holding, changedBefore, readAround, row.version, seenVersion, step, store]);

  useReadAgainWhenTimeRunsOut(row.hotelId, [confirmByOf(shown)], checkAgain);

  const hold = async (sent: ProposedPeriod) => {
    if (operation.running || holding || isLeaving()) {
      return;
    }
    const pressed = outcome.press();
    outcome.update((prev) => ({ ...prev, busy: true, ending: undefined }));
    const failure: LeftFailure = {
      title: <Translated id="dates.failed" />,
      subject: <StaySubject end={shown.end} room={shown.roomName} start={shown.start} />,
      hotel: failureHotel(shown.hotelId),
    };
    const settled = await operation.run(
      { hotelId: shown.hotelId, reservationId: shown.reservationId, version: shown.version, ...sent },
      'hold',
    );
    if (!settled) {
      outcome.update((prev) => ({ ...prev, busy: false }));
      return;
    }
    const kind = refusalOf(settled.answer);
    const repeatedVersion = settled.repeated && settled.answer.kind === 'done' ? settled.answer.version : undefined;

    if (pressed.left()) {
      void readAll(shown.hotelId);
      if (kind !== 'done') {
        tell(failure);
      }
      return;
    }

    if (kind === 'failed') {
      // Refresh the lists so a hold whose answer was lost appears in "Waiting", without invalidating free rooms.
      void readLists(shown.hotelId);
      outcome.update((prev) => ({ ...prev, busy: false, ending: { kind: 'failed', period: sent } }));
      return;
    }

    if (kind === 'forbidden') {
      store.forget(step);
      outcome.update((prev) => ({ ...prev, busy: false, ending: { kind: 'forbidden', period: sent } }));
      return;
    }

    if (kind === 'refused' || kind === 'late' || kind === 'expired') {
      if (kind === 'refused') {
        checkAgain();
      }
      outcome.update((prev) => ({
        ...prev,
        busy: false,
        expired: kind === 'expired' ? true : prev.expired,
        ending: { kind, period: sent },
      }));
      return;
    }

    // Done or changed (conflict / gone / cancelled / not-waiting): read the present state while staying busy.
    const read = await readOne(shown.reservationId);
    readAround();
    if (pressed.left()) {
      if (kind !== 'done') {
        tell(failure);
      }
      return;
    }

    if (kind === 'changed') {
      if (!read) {
        outcome.update((prev) => ({ ...prev, busy: false, ending: { kind: 'failed', period: sent } }));
        return;
      }
      // The step stays open with the chosen days and waits for a new confirmation (N6, K8).
      const presentVersion = version(shown.reservationId) ?? shown.version;
      outcome.update(() => ({ busy: false, seenVersion: presentVersion, changed: true, ending: undefined, expired: false }));
      return;
    }

    // Done: clear the kept days and go back to the reservation (leaving clears `outcome`, keeping `busy` until then).
    store.setDraft(step, undefined);
    const unreadSince = read ? undefined : updatedAt(shown.reservationId);
    if (read) {
      sayChangedSince(`reservation:${shown.reservationId}/details`, t('dates.hold'), repeatedVersion, version(shown.reservationId));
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
      outcome.update((prev) => ({ ...prev, busy: false, changed: true, ending: undefined }));
      void readOne(row.reservationId);
    } else {
      outcome.update((prev) => ({
        ...prev,
        busy: false,
        expired: kind === 'expired' ? true : prev.expired,
        ending: { kind, period },
      }));
    }
    readAround();
  };

  const unanswered = operation.unfinished;

  return {
    shown,
    read,
    report,
    /** A hold is done: back to the reservation. */
    done: () => {
      setLeaving(true);
      leave({});
    },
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
