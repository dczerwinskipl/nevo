import { useState } from 'react';

import { madeUpUnfinished } from '../made-up';
import { useNotify } from '../notify';

export type Recovery =
  /** Sent before the reload, and the result is not known. `again`: "Try again" got no answer either. */
  | { kind: 'unknown'; running: boolean; again: boolean }
  /** Too old for the backend to be asked about. */
  | { kind: 'expired' }
  /** "Try again" found it done, and the entity changed since. */
  | { kind: 'changed' };

/** An operation of a step as the panel calls it: the label of its button, and the usual message when it is done. */
export interface StepOperation {
  action: string;
  done: string;
}

/** What the message about an unfinished operation needs. */
export interface StepRecovery {
  recovery: Recovery | undefined;
  /** The label of the button that started the operation. */
  action: string;
  running: boolean;
  dismiss: () => void;
  tryAgain: () => void;
}

/**
 * The unfinished operation of one step, of the one or two it has. `settled`: the operation is done, so the draft it came
 * from goes. MADE-UP: nothing is kept yet and nothing is sent; the step store takes this place.
 */
export function useRecovery({
  first,
  second,
  settled,
}: {
  first: StepOperation;
  second?: StepOperation;
  settled?: () => void;
}): StepRecovery {
  const notify = useNotify();
  const [made] = useState(madeUpUnfinished);
  const [recovery, setRecovery] = useState<Recovery | undefined>(() =>
    !made ? undefined : made.expired ? { kind: 'expired' } : { kind: 'unknown', running: false, again: false },
  );
  const { action, done } = made?.second && second ? second : first;

  return {
    recovery,
    action,
    running: recovery?.kind === 'unknown' && recovery.running,
    dismiss: () => setRecovery(undefined),
    tryAgain: () => {
      if (!made || made.expired) {
        return;
      }
      setRecovery({ kind: 'unknown', running: true, again: false });
      setTimeout(() => {
        if (made.outcome === 'lost') {
          setRecovery({ kind: 'unknown', running: false, again: true });
          return;
        }
        settled?.();
        if (made.outcome === 'changed') {
          setRecovery({ kind: 'changed' });
        } else {
          notify(done);
          setRecovery(undefined);
        }
      }, 2000);
    },
  };
}
