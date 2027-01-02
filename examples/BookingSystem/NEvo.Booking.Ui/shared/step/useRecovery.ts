import { useEffect, useRef, useState } from 'react';

import type { Answer } from '../api/answer';
import { useNotify } from '../notify';
import { useFailures, type LeftFailure } from '../panel/failures';
import { runOperation, sayChangedSince, type Operation } from './operation';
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
  /**
   * The panel says it itself: the press of its button is under way, or the message about its failure is on the screen.
   * A panel that was built again has neither, so the message about the unfinished operation takes their place.
   */
  told?: boolean;
  /** The usual notification once it is done, made from what was sent. */
  done?: (sent: Contents) => string;
  /** An answer other than done that is what was wanted, such as `gone` for a deletion. */
  doneWhen?: Answer['kind'];
  /** Done: what the application does with it, also when the step was left meanwhile. */
  applied?: (sent: Contents, left: boolean) => unknown;
  /** Reads the present state again; the version there is now, when it can be read. */
  read?: (sent: Contents) => Promise<string | undefined>;
  /** "Try again" found it done, or done and changed since, and the step is still open. */
  settled?: (sent: Contents, outcome: 'done' | 'changed', answer: Answer) => void;
  /**
   * "Try again" was answered with a refusal, which the step says as after any press. Missing in a panel that has nowhere
   * to say it: then it stands above the list.
   */
  failed?: (answer: Answer, sent: Contents) => void;
  /**
   * What stands above the list when it was not done and the step cannot say it, above all because it was left: the same
   * as after a press of the button. It is made at the press, with the names there are then.
   */
  lost: (sent: Contents) => LeftFailure;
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

/**
 * The unfinished operation of the open step. It keeps the contents it was sent with: "Try again" repeats those, whatever
 * the form holds by then, and never makes another operation. Nothing is sent before it is pressed (N3). What the message
 * has said is in the store, so a panel that is built again, and another panel of the step, say the same.
 */
export function useRecovery(operations: readonly Recoverable[], step?: string): StepRecovery {
  const own = useStep(step);
  const store = useStepStore();
  const notify = useNotify();
  const { tell } = useFailures();

  const said = store.said(own);
  const unfinished = store.unfinished(own);
  const of = unfinished && operations.find((one) => one.operation.name === unfinished.operation);
  const [openedAt] = useState(() => Date.now());
  const asked = said?.kind === 'running' || said?.kind === 'again';
  const running = said?.kind === 'running';
  const shown = unfinished && of && (asked || (!store.running(own) && !of.told)) ? unfinished : undefined;

  // The answer comes later: it meets the panel of the step as it is then.
  const latest = useRef(operations);
  useEffect(() => {
    latest.current = operations;
  });
  useEffect(() => store.attend(own, latest), [store, own]);

  const recovery: Recovery | undefined =
    said?.kind === 'changed'
      ? { kind: 'changed' }
      : said?.kind === 'expired' || (shown && openedAt - shown.at >= KEPT_FOR)
        ? { kind: 'expired' }
        : running
          ? { kind: 'unknown', running: true, again: false }
          : shown
            ? { kind: 'unknown', running: false, again: said?.kind === 'again' }
            : undefined;

  return {
    recovery,
    action: said?.action ?? of?.action ?? '',
    running,
    dismiss: () => {
      store.forget(own);
      store.say(own, undefined);
    },
    tryAgain: () => {
      if (!shown || !of || store.running(own) || said?.kind === 'running') {
        return;
      }
      const { action, operation } = of;
      // Also in a tab that stayed open: too old is found out at the press (N2).
      if (Date.now() - shown.at >= KEPT_FOR) {
        store.say(own, { action, kind: 'expired' });

        return;
      }
      const visit = store.visit(own);
      const left = () => store.visit(own) !== visit;
      const failure = of.lost(shown.contents);
      const answered = runOperation(own, operation, shown.contents, shown);
      // The label is kept, because the entry goes with the answer.
      store.say(own, { action, kind: 'running' });
      void answered.then(async (result) => {
        if (!result) {
          return;
        }
        const { answer, contents } = result;
        // Found by the name of the operation, so it is the entry of these contents.
        const now = () => (store.attendant(own, operation.name) as Recoverable | undefined) ?? of;
        const say = (kind: 'again' | 'expired' | undefined) => {
          if (!left()) {
            store.say(own, kind && { action, kind });
          }
        };
        if (answer.kind === 'unknown' || answer.kind === 'too-old') {
          say(answer.kind === 'unknown' ? 'again' : 'expired');
          if (left()) {
            tell(failure);
          }
        } else if (answer.kind !== 'done' && answer.kind !== of.doneWhen) {
          say(undefined);
          const { failed } = now();
          if (failed && !left()) {
            failed(answer, contents);
          } else {
            tell(failure);
          }
        } else {
          // What is said of it is made before the application takes it over, which changes what the names are.
          const message = of.done?.(contents);
          await of.applied?.(contents, left());
          const present = await now().read?.(contents);
          const changed =
            answer.kind === 'done' &&
            !left() &&
            sayChangedSince(own, action, answer.version, present);
          if (message && !changed) {
            notify(message);
          }
          if (!left()) {
            now().settled?.(contents, changed ? 'changed' : 'done', answer);
          }
          if (!changed) {
            say(undefined);
          }
        }
      });
    },
  };
}
