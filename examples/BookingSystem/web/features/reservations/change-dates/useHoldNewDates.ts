import { today } from '@internationalized/date';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useNavigate, useRouter, useRouterState } from '@tanstack/react-router';
import { useCallback, useEffect, useRef, useState } from 'react';

import { freeRoomsKey } from '../../rooms/read-model';
import { useArrivalHandoff } from '../arrivalHandoff';
import { canChangeDates } from '../canChangeDates';
import {
  confirmByOf,
  readAgain,
  readListsAgain,
  readOne,
  reservationKey,
  useClock,
  type Reservation,
} from '../read-model';
import { contentOf, type ActionOutcome } from '../writeOutcome';
import { matchesOwnProposal, proposeDates, type ProposedPeriod } from './proposeDates';

export type HoldEndingKind = 'failed' | 'refused' | 'late' | 'forbidden';

interface HoldEnding {
  kind: HoldEndingKind;
  period: ProposedPeriod;
}

const samePeriod = (a: ProposedPeriod | undefined, b: ProposedPeriod | undefined) =>
  a !== undefined && b !== undefined && a.start === b.start && a.end === b.end;

/**
 * Holds new dates for a reservation: guards entry and live countdown eligibility, watches for concurrent changes while
 * the step is open, scopes every ending to the sent days, and returns cleanly to the reservation panel.
 */
export function useHoldNewDates(row: Reservation) {
  const navigate = useNavigate();
  const router = useRouter();
  const queries = useQueryClient();
  const { handOff } = useArrivalHandoff();
  const fromPanel = useRouterState({
    select: (state) => (state.location.state as { fromPanel?: string }).fromPanel === row.reservationId,
  });

  // Snapshot of the reservation as the user saw it when opening "Change dates".
  const [shown] = useState(row);
  const clock = useClock(confirmByOf(shown));
  const eligible = canChangeDates(shown, clock, today('UTC').toString());
  const [busy, setBusy] = useState(false);
  const [ending, setEnding] = useState<HoldEnding>();
  const [unansweredPeriod, setUnansweredPeriod] = useState<ProposedPeriod>();

  const sending = useRef(false);
  const unanswered = useRef<ProposedPeriod>(undefined);
  const leaving = useRef(false);
  const here = useRef(true);
  useEffect(() => {
    here.current = true;

    return () => void (here.current = false);
  }, []);

  const { mutateAsync } = useMutation({
    mutationFn: (write: () => Promise<ActionOutcome>) => write(),
    networkMode: 'always',
  });

  const readAround = useCallback(() => {
    void readListsAgain(queries, row.hotelId);
    void queries.invalidateQueries({ queryKey: freeRoomsKey(row.hotelId) });
  }, [queries, row.hotelId]);

  const returnToPanel = useCallback(
    (arrival?: { changed?: boolean; unreadSince?: number }) => {
      if (leaving.current) {
        return;
      }
      leaving.current = true;
      if (fromPanel) {
        if (arrival !== undefined) {
          handOff({ id: row.reservationId, ...arrival });
        }
        router.history.back();
        return;
      }
      void navigate({
        to: '/reservations/$reservationId',
        params: { reservationId: row.reservationId },
        search: true,
        replace: true,
        resetScroll: false,
        state: arrival !== undefined ? ({ justHeld: { id: row.reservationId, ...arrival } } as never) : undefined,
      });
    },
    [fromPanel, handOff, navigate, router, row.reservationId],
  );

  // Entry and live countdown guard: when dates can no longer be changed, return to the reservation panel.
  useEffect(() => {
    if (!eligible) {
      returnToPanel();
    }
  }, [eligible, returnToPanel]);

  // Live change detection: if a background read updates the reservation while this step is open, return to the panel.
  useEffect(() => {
    if (!eligible || sending.current || leaving.current) {
      return;
    }
    if (contentOf(row) === contentOf(shown)) {
      return;
    }
    if (matchesOwnProposal(unanswered.current, shown, row)) {
      unanswered.current = undefined;
      setUnansweredPeriod(undefined);
      readAround();
      returnToPanel({});
      return;
    }
    returnToPanel({ changed: true });
  }, [eligible, readAround, returnToPanel, row, shown]);

  const hold = async (chosen: ProposedPeriod) => {
    if (!eligible || sending.current || leaving.current) {
      return;
    }
    sending.current = true;
    setBusy(true);
    setEnding(undefined);
    const before = unanswered.current;
    try {
      const outcome = await mutateAsync(() => proposeDates(shown, chosen, before)).catch(
        (): ActionOutcome => ({ kind: 'failed' }),
      );

      if (!here.current) {
        void readAgain(queries, row.hotelId);
        return;
      }

      if (outcome.kind === 'failed') {
        if (outcome.unanswered) {
          unanswered.current = chosen;
          setUnansweredPeriod(chosen);
        }
        // Refresh the lists so a hold whose answer was lost appears in "Waiting", without invalidating free rooms.
        void readListsAgain(queries, row.hotelId);
        setEnding({ kind: 'failed', period: chosen });
        return;
      }

      unanswered.current = undefined;
      setUnansweredPeriod(undefined);

      if (
        outcome.kind === 'forbidden' ||
        outcome.kind === 'refused' ||
        outcome.kind === 'late' ||
        outcome.kind === 'expired'
      ) {
        if (outcome.kind === 'refused') {
          void queries.invalidateQueries({ queryKey: freeRoomsKey(row.hotelId) });
        }
        setEnding({ kind: outcome.kind === 'expired' ? 'failed' : outcome.kind, period: chosen });
        return;
      }

      // Done or changed by somebody: show the reservation panel with the present state.
      let read = true;
      if ((outcome.kind === 'done' || outcome.kind === 'changed') && outcome.present) {
        queries.setQueryData(reservationKey(row.reservationId), outcome.present);
      } else {
        read = await readOne(queries, row.reservationId);
      }
      readAround();
      if (!here.current) {
        return;
      }

      if (outcome.kind === 'changed') {
        if (!read) {
          setEnding({ kind: 'failed', period: chosen });
          return;
        }
        returnToPanel({ changed: true });
        return;
      }

      const unreadSince = read
        ? undefined
        : (queries.getQueryState(reservationKey(row.reservationId))?.dataUpdatedAt ?? 0);
      returnToPanel({ unreadSince });
    } finally {
      sending.current = false;
      if (here.current) {
        setBusy(false);
      }
    }
  };

  return {
    eligible,
    busy,
    endingFor: (period: ProposedPeriod | undefined) =>
      samePeriod(ending?.period, period) ? ending?.kind : undefined,
    isUnanswered: (period: ProposedPeriod | undefined) => samePeriod(unansweredPeriod, period),
    clear: () => {
      // Keep `unanswered` until an answer or reading settles it so a lost-answer proposal is never misread as changed.
      setEnding(undefined);
    },
    hold: (period: ProposedPeriod) => void hold(period),
  };
}
