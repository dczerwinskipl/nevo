import { useCallback, useState } from 'react';

import { useStep, useStepStore } from './useStep';

/**
 * The draft of the form of a step. `read` takes what the tab kept: what it does not recognise is not there. Read live
 * from the step store so a draft settled after a layout rebuild or "Try again" updates the mounted form immediately.
 */
export function useStepDraft<Draft>(read: (kept: unknown) => Draft | undefined) {
  const step = useStep();
  const store = useStepStore();
  const kept = read(store.draft(step));
  // A form of a step that was left writes nothing into the one that was opened after it.
  const [visit] = useState(() => store.visit(step));
  const keep = useCallback(
    (draft: unknown) => {
      if (store.visit(step) === visit) {
        store.setDraft(step, draft);
      }
    },
    [store, step, visit],
  );

  return [kept, keep] as const;
}
