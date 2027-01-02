import { createContext, type RefObject } from 'react';

import type { LeftStep, PanelTarget } from '../panel';

export interface PanelFlow {
  /** What the address asks for now; `null` when it asks for the list alone. */
  target: PanelTarget | null;
  /** The arrow or the cross was pressed, and the address has not followed yet. */
  leaving: RefObject<boolean>;
  /** Nevo UI is leaving a step on its own: the address has to follow. */
  leave: (from: LeftStep) => void;
}

export const PanelFlowContext = createContext<PanelFlow | undefined>(undefined);

/** Says what the address of a page asks for; returns how to take it back when the page goes. */
export const PanelTargetContext = createContext<((owner: object, target: PanelTarget | null) => () => void) | undefined>(
  undefined,
);
