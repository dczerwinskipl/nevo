import { createContext, useContext, useSyncExternalStore } from 'react';

import { stepStore } from './steps';

/** The name of the step of a panel that the content is in, `room:<id>/room`. */
export const StepContext = createContext<string | undefined>(undefined);

/** `named`: for what the page owns outside its panel. */
export function useStep(named?: string): string {
  const step = useContext(StepContext) ?? named;
  if (step === undefined) {
    throw new Error('There is no step of a panel around this component.');
  }

  return step;
}

/** Renders again with every change of the store. */
export function useStepStore() {
  const store = stepStore();
  useSyncExternalStore(store.subscribe, store.version);

  return store;
}
