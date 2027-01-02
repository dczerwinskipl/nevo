import type { Answer } from '../../shared/api/answer';
import { useStepOutcome } from '../../shared/step/useStepOutcome';
import { refusalOf, type Failure } from './hotelRefusal';

/** Why the present name is shown beside what was typed. */
export type HotelReview = 'changed' | 'named';

interface HotelOutcome {
  failure?: Failure;
  reviewing?: HotelReview;
  conflicts: number;
}

const EMPTY: HotelOutcome = { conflicts: 0 };

/** Feature-specific failure and conflict-review state for a hotel step, stored in `shared/step`. */
export function useHotelStep({ changedSinceSeen = false }: { changedSinceSeen?: boolean } = {}) {
  const { busy, state, press, update } = useStepOutcome<HotelOutcome>(EMPTY);
  const reviewing = state.reviewing ?? (changedSinceSeen ? 'changed' : undefined);

  return {
    busy: busy as 'add' | 'save' | 'delete' | undefined,
    failure: state.failure,
    reviewing,
    conflicts: state.conflicts,
    press,
    clearFailure: () => update((prev) => ({ ...prev, failure: undefined })),
    finish(failed?: Failure) {
      update((prev) => ({
        failure: failed,
        conflicts: failed?.kind === 'changed' ? prev.conflicts + 1 : prev.conflicts,
        reviewing:
          failed?.kind === 'changed' || failed?.kind === 'named'
            ? failed.kind
            : !failed || failed.kind === 'unread'
              ? undefined
              : prev.reviewing,
      }));
    },
    setFailure: (failure: Failure | undefined) => update((prev) => ({ ...prev, failure })),
    dismiss: () => update((prev) => ({ ...prev, failure: undefined, reviewing: undefined })),
    /** Says a refusal that "Try again" was answered with. */
    report(action: 'add' | 'save' | 'delete', answer: Answer) {
      const kind = refusalOf(answer);
      if (kind === 'done') {
        return;
      }
      update((prev) => ({
        failure: { action, kind },
        conflicts: kind === 'changed' ? prev.conflicts + 1 : prev.conflicts,
        reviewing: kind === 'changed' ? 'changed' : prev.reviewing,
      }));
    },
  };
}

export type HotelStep = ReturnType<typeof useHotelStep>;
