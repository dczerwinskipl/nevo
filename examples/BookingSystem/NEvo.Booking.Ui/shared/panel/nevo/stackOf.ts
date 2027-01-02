import type { PanelTarget } from '../panel';

/** The steps of the panel that the address asks for, the first one first: `room:<id>/room`. */
export function stackOf(target: PanelTarget | null): string[] {
  if (!target) {
    return [];
  }
  const { key, addresses } = target.params;
  const steps = Object.keys(addresses);

  return (steps.includes(target.step) ? steps.slice(0, steps.indexOf(target.step) + 1) : [target.step]).map(
    (step) => `${key}/${step}`,
  );
}
