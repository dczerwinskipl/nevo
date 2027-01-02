import type { Answer } from '../../shared/api/answer';
import { useStepOutcome } from '../../shared/step/useStepOutcome';
import { refusalOf, type RoomActionFailure } from './roomRefusal';

interface RoomOutcome {
  failure?: RoomActionFailure;
  reviewing: boolean;
  conflicts: number;
}

const EMPTY: RoomOutcome = { reviewing: false, conflicts: 0 };

/** Feature-specific failure and conflict-review state for a room step, stored in `shared/step`. */
export function useRoomStep({ changedSinceSeen = false }: { changedSinceSeen?: boolean } = {}) {
  const { busy, state, press, update } = useStepOutcome<RoomOutcome>(EMPTY);
  const reviewing = state.reviewing || changedSinceSeen;

  return {
    busy: busy as 'save' | 'take' | undefined,
    failure: state.failure,
    reviewing,
    conflicts: state.conflicts,
    press,
    clearFailure: () => update((prev) => ({ ...prev, failure: undefined })),
    finish(failed?: RoomActionFailure) {
      update((prev) => ({
        failure: failed,
        conflicts: failed?.kind === 'changed' ? prev.conflicts + 1 : prev.conflicts,
        reviewing:
          failed?.kind === 'changed'
            ? true
            : !failed || failed.kind === 'unread'
              ? false
              : prev.reviewing,
      }));
    },
    setFailure: (failure: RoomActionFailure | undefined) => update((prev) => ({ ...prev, failure })),
    dismiss: () => update((prev) => ({ ...prev, failure: undefined, reviewing: false })),
    /** Says a refusal that "Try again" was answered with. */
    report(action: 'save' | 'take', answer: Answer) {
      const kind = refusalOf(answer);
      if (kind === 'done') {
        return;
      }
      update((prev) => ({
        failure: { action, kind },
        conflicts: kind === 'changed' ? prev.conflicts + 1 : prev.conflicts,
        reviewing: kind === 'changed' ? true : prev.reviewing,
      }));
    },
  };
}

export type RoomStep = ReturnType<typeof useRoomStep>;
