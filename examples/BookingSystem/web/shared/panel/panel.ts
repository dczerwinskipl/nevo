import type { SecondaryStackDefinition } from '@nevo/ui';
import { createContext, type RefObject } from 'react';

/** What every step of one panel is told when the panel opens. It does not change while the panel is open. */
export interface PanelParams {
  /** Two addresses with the same key are steps of one panel; another key is another panel. */
  key: string;
  /** The address of the list, where the cross leads. */
  list: string;
  /** The address of each step. The first step is named by the definition. */
  addresses: Readonly<Record<string, string>>;
  /** The reservation, room or hotel of the panel. */
  id?: string;
  /** Parameters of the address that are only of this panel and go with it. */
  ownSearch?: readonly string[];
}

export type PanelDefinition = SecondaryStackDefinition<PanelParams, PanelParams, Record<string, object>>;

/** The panel and the step that an address asks for. */
export interface PanelTarget {
  definition: PanelDefinition;
  params: PanelParams;
  step: string;
  /** For the second step: the address of the first, and the text key of its name. */
  parent?: { address: string; name: string };
}

export interface PanelFlow {
  /** What the address asks for now; `null` when it asks for the list alone. */
  target: PanelTarget | null;
  /** The arrow or the cross was pressed, and the address has not followed yet. */
  leaving: RefObject<boolean>;
  /** Nevo UI is leaving a step on its own: the address has to follow. */
  leave: (from: LeftStep) => void;
}

export interface LeftStep {
  params: PanelParams;
  /** For a second step: where the arrow goes. */
  former?: string;
}

export const PanelFlowContext = createContext<PanelFlow | undefined>(undefined);

/** For the content of a panel: the panel it is in. */
export const PanelContext = createContext<PanelParams | undefined>(undefined);

/** The router also takes an address with a slash at its end. */
export const withoutSlash = (pathname: string) => pathname.replace(/(.)\/$/, '$1');

/** Whether the address still asks for this panel, in any of its steps. */
export const isAddressOf = (params: PanelParams, pathname: string) =>
  Object.values(params.addresses).includes(withoutSlash(pathname));

/** The parameters of the list, without those of the panel that is left. */
export const searchWithout = (search: object, own: readonly string[] = []) =>
  Object.fromEntries(Object.entries(search).filter(([name]) => !own.includes(name)));
