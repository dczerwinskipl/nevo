import { useStep, useStepStore } from './useStep';

/**
 * In-memory state of the open step's actions, owned by the step store: which action is running (`runningAction`),
 * the last outcome/failure, and `press()` for left/overtaken guards. Automatically cleared when the step is left.
 */
export function useStepOutcome<Outcome>(empty: Outcome, named?: string) {
  const step = useStep(named);
  const store = useStepStore();
  const raw = store.outcome(step) as Outcome | undefined;

  return {
    step,
    busy: store.runningAction(step),
    state: raw ?? empty,
    press: () => store.press(step),
    update: (change: (prev: Outcome) => Outcome | undefined) => {
      const next = change((store.outcome(step) as Outcome | undefined) ?? empty);
      store.setOutcome(step, next);
    },
    clear: () => store.setOutcome(step, undefined),
  };
}
