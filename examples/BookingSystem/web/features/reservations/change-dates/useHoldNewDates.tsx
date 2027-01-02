import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useCallback, useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { useHotel, useHotelLabel } from '../../../shared/hotel';
import { Translated, type LeftFailure } from '../../../shared/panel/failures';
import type { Answer } from '../../../shared/api/answer';
import { useStepAnswer } from '../../../shared/panel/useStepAnswer';
import { sayChangedSince } from '../../../shared/step/operation';
import { stepStore } from '../../../shared/step/steps';
import { useStep, useStepStore } from '../../../shared/step/useStep';
import { freeRoomsKey } from '../../rooms/read-model';
import { readAgain, readListsAgain, readOne, reservationKey, type Reservation } from '../read-model';
import { contentOf, outcomeOf, type ActionOutcome } from '../writeOutcome';
import { StaySubject } from '../StaySubject';
import { holdDatesOperation } from './operations';
import { matchesOwnProposal, proposeDates, samePeriod, type ProposedPeriod } from './proposeDates';
import { useReturnToReservation } from './useReturnToReservation';
import { useShownReservation } from './useShownReservation';

export type HoldEndingKind = 'failed' | 'refused' | 'late' | 'forbidden' | 'expired';

interface HoldEnding {
  kind: HoldEndingKind;
  /** Missing in a panel that was built again: the chosen days are gone with the former one. */
  period?: ProposedPeriod;
}

/** What the open step learns from a press: how it ended, or that somebody changed the reservation. */
type HoldAnswer = HoldEnding | { kind: 'changed'; unseen: boolean } | undefined;

/** What the tab kept is read as anything. */
const isPeriod = (contents: Record<string, unknown>): contents is Record<string, unknown> & ProposedPeriod =>
  typeof contents.start === 'string' && typeof contents.end === 'string';

/**
 * Holds the chosen days as new dates of the reservation the user sees, and says how that ended. A done one goes back to
 * the reservation, also when a reading shows that an unanswered press for the days still `chosen` did it.
 */
export function useHoldNewDates(
  row: Reservation,
  chosen: ProposedPeriod | undefined,
  changedBefore: boolean,
) {
  const queries = useQueryClient();
  const { t } = useTranslation();
  const { leave, isLeaving } = useReturnToReservation(row.reservationId);
  const [busy, setBusy] = useState(false);
  const [ending, setEnding] = useState<HoldEnding>();
  const step = useStep();
  const kept = useStepStore().unfinished(step);
  // The press for new dates that has no answer, also one from before a reload.
  const unanswered =
    kept?.operation === holdDatesOperation.name && isPeriod(kept.contents) ? kept.contents : undefined;
  // The server said that the time to confirm is over, also when the clock here is behind.
  const [expired, setExpired] = useState(false);
  const sending = useRef(false);

  const { shown, changed, own, markChanged } = useShownReservation(row, {
    held: busy,
    // The reservation that now carries the unanswered proposal is not a change by somebody else.
    isOwn: (seen) => matchesOwnProposal(unanswered, chosen, seen, row),
    onFollow: () => {
      setEnding(undefined);
      setExpired(false);
    },
    changedBefore,
  });

  const press = useStepAnswer<HoldAnswer>('hold', (answer, rebuilt) => {
    if (answer?.kind === 'changed') {
      // A change that the reading shows is followed by itself.
      if (answer.unseen || rebuilt) {
        markChanged();
      }
    } else if (answer) {
      setExpired(answer.kind === 'expired');
      // A refusal is said under the chosen days, so without them it is a failure above the button.
      setEnding(rebuilt ? { kind: answer.kind === 'refused' ? 'failed' : answer.kind } : answer);
    }
  });
  const { name: hotelName } = useHotel();
  const hotelLabel = useHotelLabel();

  const { mutateAsync } = useMutation({
    mutationFn: (write: () => Promise<ActionOutcome | undefined>) => write(),
    networkMode: 'always',
  });

  const readAround = useCallback(() => {
    void readListsAgain(queries, row.hotelId);
    void queries.invalidateQueries({ queryKey: freeRoomsKey(row.hotelId) });
  }, [queries, row.hotelId]);

  useEffect(() => {
    if (own && !busy) {
      readAround();
      leave({});
    }
  }, [own, busy, leave, readAround]);

  const hold = async (sent: ProposedPeriod) => {
    if (sending.current || isLeaving()) {
      return;
    }
    sending.current = true;
    setBusy(true);
    setEnding(undefined);
    const pressed = press();
    const failure: LeftFailure = {
      title: <Translated id="dates.failed" />,
      subject: <StaySubject end={shown.end} room={shown.roomName} start={shown.start} />,
      hotel: { id: shown.hotelId, name: hotelLabel(shown.hotelId, hotelName) },
    };
    try {
      const outcome = await mutateAsync(() =>
        proposeDates(step, shown, sent, samePeriod(unanswered, sent)),
      ).catch((): ActionOutcome => ({ kind: 'failed' }));

      if (!outcome) {
        pressed.drop();
        return;
      }
      if (pressed.left()) {
        void readAgain(queries, row.hotelId);
        pressed.answer(undefined, outcome.kind === 'done' ? undefined : failure);
        return;
      }

      if (outcome.kind === 'failed') {
        // Refresh the lists so a hold whose answer was lost appears in "Waiting", without invalidating free rooms.
        void readListsAgain(queries, row.hotelId);
        pressed.answer({ kind: 'failed', period: sent }, failure);
        return;
      }

      if (outcome.kind === 'forbidden') {
        // What was sent goes with the right.
        stepStore().forget(step);
      }

      if (
        outcome.kind === 'forbidden' ||
        outcome.kind === 'refused' ||
        outcome.kind === 'late' ||
        outcome.kind === 'expired'
      ) {
        if (outcome.kind === 'refused') {
          void queries.invalidateQueries({ queryKey: freeRoomsKey(row.hotelId) });
        }
        pressed.answer({ kind: outcome.kind, period: sent }, failure);
        return;
      }

      // Done or changed by somebody: read the present state.
      let read = true;
      if ((outcome.kind === 'done' || outcome.kind === 'changed') && outcome.present) {
        queries.setQueryData(reservationKey(row.reservationId), outcome.present);
      } else {
        read = await readOne(queries, row.reservationId);
      }
      // After a change that the step follows, it is `useShownReservation` that reads again.
      if (outcome.kind !== 'changed' || !read || pressed.left()) {
        readAround();
      }
      if (pressed.left()) {
        pressed.answer(undefined, outcome.kind === 'done' ? undefined : failure);
        return;
      }

      if (outcome.kind === 'changed') {
        if (!read) {
          pressed.answer({ kind: 'failed', period: sent }, failure);
          return;
        }
        // The step stays, with the chosen days, and waits for a new confirmation.
        const present = queries.getQueryData<Reservation>(reservationKey(row.reservationId))!;
        pressed.answer({ kind: 'changed', unseen: contentOf(present) === contentOf(shown) });
        return;
      }

      const unreadSince = read
        ? undefined
        : (queries.getQueryState(reservationKey(row.reservationId))?.dataUpdatedAt ?? 0);
      // A repetition that finds the reservation changed since says so where the step goes back to (N4).
      if (outcome.kind === 'done' && read) {
        const present = queries.getQueryData<Reservation>(reservationKey(row.reservationId))?.version;
        sayChangedSince(`reservation:${row.reservationId}/details`, t('dates.hold'), outcome.repeatedAs, present);
      }
      pressed.answer(undefined);
      leave({ unreadSince });
    } finally {
      sending.current = false;
      // Until the step has gone, it keeps what the user saw.
      if (!isLeaving()) {
        setBusy(false);
      }
    }
  };

  /** The present version, for a hold that "Try again" found done. */
  const read = async () => {
    const found = await readOne(queries, row.reservationId);
    readAround();

    return found ? queries.getQueryData<Reservation>(reservationKey(row.reservationId))?.version : undefined;
  };

  /** Says a refusal that "Try again" was answered with, as after a press of the button. */
  const report = (answer: Answer, period: ProposedPeriod) => {
    const outcome = outcomeOf(answer);
    if (outcome.kind === 'done') {
      return;
    }
    if (outcome.kind === 'changed') {
      markChanged();
      void readOne(queries, row.reservationId);
    } else {
      setExpired(outcome.kind === 'expired');
      setEnding({ kind: outcome.kind, period });
    }
    readAround();
  };

  return {
    read,
    report,
    /** A hold is done: back to the reservation. */
    done: () => leave({}),
    shown,
    changed,
    busy,
    expired,
    endingFor: (period: ProposedPeriod | undefined) =>
      ending && (ending.period === undefined || samePeriod(ending.period, period)) ? ending.kind : undefined,
    isUnanswered: (period: ProposedPeriod | undefined) => samePeriod(unanswered, period),
    // What is unanswered stays until an answer or a reading settles it, so it is never taken for a change.
    clear: () => setEnding(undefined),
    hold: (period: ProposedPeriod) => void hold(period),
  };
}
