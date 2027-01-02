import { useCallback, useState } from 'react';

import { useStep, useStepStore } from './useStep';

/**
 * The draft of the form of a step. `read` takes what the tab kept: what it does not recognise is not there. The first
 * value is what was kept when the form was built, so after a reload, a sign-in or a change of the layout.
 */
export function useStepDraft<Draft>(read: (kept: unknown) => Draft | undefined) {
  const step = useStep();
  const store = useStepStore();
  const [kept] = useState(() => read(store.draft(step)));
  // What is kept is what the tab can hold; `read` makes a draft of it again.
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
