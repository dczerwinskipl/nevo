import { useEffect, useRef, useState } from 'react';

import { madeUpUnfinished } from '../made-up';
import { useNotify } from '../notify';
import { sentContents, type Form, type SentContents } from './restored';

export type Recovery =
  /** Sent before the reload, and the result is not known. `again`: "Try again" got no answer either. */
  | { kind: 'unknown'; running: boolean; again: boolean }
  /** Too old for the backend to be asked about. */
  | { kind: 'expired' }
  /** "Try again" found it done, and the entity changed since. */
  | { kind: 'changed' };

/** An operation of a step as the panel calls it: the label of its button, and the usual message when it is done. */
export interface StepOperation<Sent = never> {
  action: string;
  /** The usual notification once it is done, made from what was sent. None where the real action shows none. */
  done?: (sent?: Sent) => string;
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
 * The unfinished operation of the open step. It keeps the contents it was sent with: "Try again" repeats those, whatever
 * the form holds by then. `settled` is told them when the first operation turns out done or changed, so that the step
 * clears only a draft that still equals them. MADE-UP: nothing is kept yet and nothing is sent; the step store takes
 * this place.
 */
export function useRecovery<F extends Form>({
  form,
  first,
  second,
  settled,
}: {
  form?: F;
  first: StepOperation<SentContents<F>>;
  second?: StepOperation;
  settled?: (sent: SentContents<F>, outcome: 'done' | 'changed') => void;
}): StepRecovery {
  const notify = useNotify();
  const [made] = useState(madeUpUnfinished);
  const [sent] = useState(() => (form ? sentContents(form) : undefined));
  const [recovery, setRecovery] = useState<Recovery | undefined>(() =>
    !made ? undefined : made.expired ? { kind: 'expired' } : { kind: 'unknown', running: false, again: false },
  );
  const other = Boolean(made?.second && second);
  const { action } = other ? second! : first;

  // The answer comes later: it meets the step as it is then, and no step that has been left.
  const latest = useRef(settled);
  const open = useRef(false);
  useEffect(() => {
    latest.current = settled;
  });
  useEffect(() => {
    open.current = true;
    return () => {
      open.current = false;
    };
  }, []);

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
      const done = other ? second!.done?.() : first.done?.(sent);
      setTimeout(() => {
        if (made.outcome === 'lost') {
          setRecovery({ kind: 'unknown', running: false, again: true });
          return;
        }
        setRecovery(made.outcome === 'changed' ? { kind: 'changed' } : undefined);
        if (made.outcome === 'done' && done) {
          notify(done);
        }
        if (!other && sent && open.current) {
          latest.current?.(sent, made.outcome);
        }
      }, 2000);
    },
  };
}
