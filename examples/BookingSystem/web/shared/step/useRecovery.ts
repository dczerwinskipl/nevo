import { useEffect, useRef, useState } from 'react';

import type { Answer } from '../api/answer';
import { useNotify } from '../notify';
import { useFailures, type LeftFailure } from '../panel/failures';
import { runOperation, type Operation } from './operation';
import { KEPT_FOR } from './steps';
import { useStep, useStepStore } from './useStep';

export type Recovery =
  /** Sent, and the result is not known. `again`: "Try again" got no answer either. */
  | { kind: 'unknown'; running: boolean; again: boolean }
  /** Too old for the backend to be asked about. */
  | { kind: 'expired' }
  /** "Try again" found it done, and the entity changed since. */
  | { kind: 'changed' };

/** An operation of a step, as the message about an unfinished one needs it. */
export interface RecoverableOperation<Contents extends object> {
  operation: Operation<Contents>;
  /** The label of the button that starts it. */
  action: string;
  /** False when the present state has no such button: then the message stands also for what was sent in this visit. */
  offered?: boolean;
  /** The usual notification once it is done, made from what was sent. */
  done?: (sent: Contents) => string;
  /** Reads the present state again; the version there is now, when it can be read. */
  read?: (sent: Contents) => Promise<string | undefined>;
  /** "Try again" found it done, or done and changed since, and the step is still open. */
  settled?: (sent: Contents, outcome: 'done' | 'changed', answer: Answer) => void;
  /** "Try again" was answered with a refusal, which the step says as after any press. */
  failed?: (answer: Answer, sent: Contents) => void;
  /** What stands above the list when such an answer comes after the step was left. */
  lost?: (sent: Contents) => LeftFailure;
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

/** The operations of one step have different contents; each entry keeps its own together. */
// eslint-disable-next-line @typescript-eslint/no-explicit-any -- the contents of each are only handed back to itself
export type Recoverable = RecoverableOperation<any>;

/** What was said about the operation last asked about; it outlasts the entry in the store. */
interface Said {
  action: string;
  kind: 'expired' | 'changed' | 'running' | 'again';
}

/**
 * The unfinished operation of the open step. It keeps the contents it was sent with: "Try again" repeats those, whatever
 * the form holds by then. Nothing is sent before it is pressed (N3).
 */
export function useRecovery(operations: readonly Recoverable[], step?: string): StepRecovery {
  const own = useStep(step);
  const store = useStepStore();
  const notify = useNotify();
  const { tell } = useFailures();
  const [said, setSaid] = useState<Said>();

  const unfinished = store.unfinished(own);
  const of = unfinished && operations.find((one) => one.operation.name === unfinished.operation);
  const [openedAt] = useState(() => Date.now());
  // Sent in this visit, the message above its button says it, while there is one.
  const shown =
    unfinished && of && (said?.kind === 'running' || said?.kind === 'again' || store.restored(own) || of.offered === false)
      ? unfinished
      : undefined;
  // Pressed again with other contents, or by its own button: what was said about the former one goes.
  const running = store.running(own) && said?.kind === 'running';

  // The answer comes later: it meets the step as it is then.
  const latest = useRef(operations);
  useEffect(() => {
    latest.current = operations;
  });

  const recovery: Recovery | undefined =
    said?.kind === 'changed'
      ? { kind: 'changed' }
      : said?.kind === 'expired' || (shown && openedAt - shown.at >= KEPT_FOR)
        ? { kind: 'expired' }
        : shown
          ? { kind: 'unknown', running, again: said?.kind === 'again' }
          : undefined;

  return {
    recovery,
    action: said?.action ?? of?.action ?? '',
    running,
    dismiss: () => {
      store.forget(own);
      setSaid(undefined);
    },
    tryAgain: () => {
      if (!shown || !of || store.running(own)) {
        return;
      }
      const { action, operation } = of;
      const sent = shown.contents;
      // The label is kept, because the entry goes with the answer.
      setSaid({ action, kind: 'running' });
      void runOperation(own, operation, sent).then(async (result) => {
        if (!result) {
          return;
        }
        const { answer, contents } = result;
        const now = () => latest.current.find((one) => one.operation.name === operation.name) ?? of;
        if (answer.kind === 'unknown') {
          setSaid({ action, kind: 'again' });
        } else if (answer.kind === 'too-old') {
          setSaid({ action, kind: 'expired' });
        } else if (answer.kind !== 'done') {
          setSaid(undefined);
          if (store.isLeft(own)) {
            const failure = now().lost?.(contents);
            if (failure) {
              tell(failure);
            }
          } else {
            now().failed?.(answer, contents);
          }
        } else {
          const present = await now().read?.(contents);
          const changed = answer.version !== null && present !== undefined && present !== answer.version;
          setSaid(changed ? { action, kind: 'changed' } : undefined);
          const message = changed ? undefined : now().done?.(contents);
          if (message) {
            notify(message);
          }
          if (!store.isLeft(own)) {
            now().settled?.(contents, changed ? 'changed' : 'done', answer);
          }
        }
      });
    },
  };
}
