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
  const keep = useCallback((draft: unknown) => store.setDraft(step, draft), [store, step]);

  return [kept, keep] as const;
}
