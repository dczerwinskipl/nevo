import { useSyncExternalStore } from 'react';

import type { Answer } from '../../shared/api/answer';
import type { Steps } from '../../shared/step/steps';
import { useStep, useStepStore } from '../../shared/step/useStep';
import { refusalOf, type Failure } from './hotelRefusal';

/** Why the present name is shown beside what was typed. */
export type HotelReview = 'changed' | 'named';

export interface HotelStepState {
  busy?: 'add' | 'save' | 'delete';
  failure?: Failure;
  reviewing?: HotelReview;
  conflicts: number;
}

const EMPTY: HotelStepState = { conflicts: 0 };

interface StoreMemory {
  states: Map<string, HotelStepState>;
  presses: Map<string, number>;
  listeners: Set<() => void>;
}

const byStore = new WeakMap<Steps, StoreMemory>();

function memoryOf(store: Steps): StoreMemory {
  let mem = byStore.get(store);
  if (!mem) {
    mem = { states: new Map(), presses: new Map(), listeners: new Set() };
    byStore.set(store, mem);
  }

  return mem;
}

/**
 * In-memory state of the open hotel step's actions (what runs, last failure, conflict review). Scoped to the current
 * step store and visit so it survives layout rebuilds (resize) without persisting to sessionStorage or leaking across
 * reloads or visits.
 */
export function useHotelStep({ changedSinceSeen = false }: { changedSinceSeen?: boolean } = {}) {
  const step = useStep();
  const store = useStepStore();
  const visit = store.visit(step);
  const key = `${step}@${visit}`;
  const mem = memoryOf(store);

  const raw = useSyncExternalStore(
    (listener) => {
      mem.listeners.add(listener);

      return () => void mem.listeners.delete(listener);
    },
    () => mem.states.get(key) ?? EMPTY,
    () => EMPTY,
  );
  // A restored draft of a name that was changed meanwhile starts in conflict review (N9).
  const reviewing = raw.reviewing ?? (changedSinceSeen ? 'changed' : undefined);

  const patch = (update: (prev: HotelStepState) => HotelStepState) => {
    const next = update(mem.states.get(key) ?? EMPTY);
    if (!next.busy && !next.failure && !next.reviewing && next.conflicts === 0) {
      mem.states.delete(key);
    } else {
      mem.states.set(key, next);
    }
    mem.listeners.forEach((listener) => listener());
  };

  return {
    busy: raw.busy,
    failure: raw.failure,
    reviewing,
    conflicts: raw.conflicts,
    /** Marks a press (action or read-only retry) and returns guards for leaving or being overtaken. */
    press() {
      const next = (mem.presses.get(key) ?? 0) + 1;
      mem.presses.set(key, next);

      return {
        left: () => store.visit(step) !== visit,
        overtaken: () => (mem.presses.get(key) ?? 0) !== next,
      };
    },
    start(action: 'add' | 'save' | 'delete') {
      patch((prev) => ({ ...prev, busy: action, failure: undefined }));
    },
    finish(failed?: Failure) {
      patch((prev) => {
        const conflicts = failed?.kind === 'changed' ? prev.conflicts + 1 : prev.conflicts;
        const nextReview =
          failed?.kind === 'changed' || failed?.kind === 'named'
            ? failed.kind
            : !failed || failed.kind === 'unread'
              ? undefined
              : prev.reviewing;

        return { busy: undefined, failure: failed, reviewing: nextReview, conflicts };
      });
    },
    setFailure(failure: Failure | undefined) {
      patch((prev) => ({ ...prev, failure }));
    },
    dismiss() {
      patch((prev) => ({ ...prev, failure: undefined, reviewing: undefined }));
    },
    /** Says a refusal that "Try again" was answered with. */
    report(action: 'add' | 'save' | 'delete', answer: Answer) {
      const kind = refusalOf(answer);
      if (kind === 'done') {
        return;
      }
      patch((prev) => ({
        ...prev,
        failure: { action, kind },
        conflicts: kind === 'changed' ? prev.conflicts + 1 : prev.conflicts,
        reviewing: kind === 'changed' ? 'changed' : prev.reviewing,
      }));
    },
  };
}

export type HotelStep = ReturnType<typeof useHotelStep>;
