import { useSyncExternalStore } from 'react';

import type { Answer } from '../../shared/api/answer';
import type { Steps } from '../../shared/step/steps';
import { useStep, useStepStore } from '../../shared/step/useStep';
import { refusalOf, type RoomActionFailure } from './roomRefusal';

export interface RoomStepState {
  busy?: 'save' | 'take';
  failure?: RoomActionFailure;
  reviewing: boolean;
  conflicts: number;
}

const EMPTY: RoomStepState = { reviewing: false, conflicts: 0 };

interface StoreMemory {
  states: Map<string, RoomStepState>;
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
 * In-memory state of the open room step's actions (what runs, last failure, conflict review). Scoped to the current
 * step store and visit so it survives layout rebuilds (resize) without persisting to sessionStorage or leaking across
 * reloads or visits.
 */
export function useRoomStep({ changedSinceSeen = false }: { changedSinceSeen?: boolean } = {}) {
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
  // A restored draft of a room that was changed meanwhile starts in conflict review (N9).
  const reviewing = raw.reviewing || changedSinceSeen;

  const patch = (update: (prev: RoomStepState) => RoomStepState) => {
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
    start(action: 'save' | 'take') {
      patch((prev) => ({ ...prev, busy: action, failure: undefined }));
    },
    finish(failed?: RoomActionFailure) {
      patch((prev) => {
        const conflicts = failed?.kind === 'changed' ? prev.conflicts + 1 : prev.conflicts;
        const nextReview =
          failed?.kind === 'changed'
            ? true
            : !failed || failed.kind === 'unread'
              ? false
              : prev.reviewing;

        return { busy: undefined, failure: failed, reviewing: nextReview, conflicts };
      });
    },
    setFailure(failure: RoomActionFailure | undefined) {
      patch((prev) => ({ ...prev, failure }));
    },
    dismiss() {
      patch((prev) => ({ ...prev, failure: undefined, reviewing: false }));
    },
    /** Says a refusal that "Try again" was answered with. */
    report(action: 'save' | 'take', answer: Answer) {
      const kind = refusalOf(answer);
      if (kind === 'done') {
        return;
      }
      patch((prev) => ({
        ...prev,
        failure: { action, kind },
        conflicts: kind === 'changed' ? prev.conflicts + 1 : prev.conflicts,
        reviewing: kind === 'changed' ? true : prev.reviewing,
      }));
    },
  };
}

export type RoomStep = ReturnType<typeof useRoomStep>;
