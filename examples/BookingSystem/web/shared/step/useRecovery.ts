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

/**
 * The unfinished operation of one step. `done`: the usual message of the action. `settled`: the operation is done, so
 * the draft it came from goes. MADE-UP: nothing is kept yet and nothing is sent.
 */
export function useRecovery({ done, settled }: { done: string; settled?: () => void }) {
  const notify = useNotify();
  const [made] = useState(madeUpUnfinished);
  const [recovery, setRecovery] = useState<Recovery | undefined>(() =>
    !made ? undefined : made.expired ? { kind: 'expired' } : { kind: 'unknown', running: false, again: false },
  );

  return {
    recovery,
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

export type StepRecovery = ReturnType<typeof useRecovery>;
