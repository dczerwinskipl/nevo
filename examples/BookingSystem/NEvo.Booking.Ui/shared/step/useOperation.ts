import { runOperation, type Operation } from './operation';
import { useStep, useStepStore } from './useStep';

/** The operations of the open step: one runs at a time, and one may be without a result. */
export function useOperation<Contents extends object>(operation: Operation<Contents>, named?: string) {
  const step = useStep(named);
  const store = useStepStore();
  const unfinished = store.unfinished(step);
  const own = unfinished?.operation === operation.name ? unfinished : undefined;

  return {
    running: store.running(step),
    /** Sent, and the result is not known. */
    // Kept under this operation's name, so these are the contents of this operation.
    unfinished: own && (own.contents as Contents),
    /** `undefined` when another operation of the step is running. */
    run: (contents: Contents, action?: string) => runOperation(step, operation, contents, undefined, action),
    /** Whether the step was left: what comes now goes to the list. */
    left: () => store.isLeft(step),
  };
}
