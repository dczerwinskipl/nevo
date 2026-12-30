import { createContext, useCallback, useContext, useMemo, useState } from 'react';

/**
 * State carried into the panel of a reservation after holding it from the summary, from "Reserve again", or from
 * "Change dates". Only "Reserve again" has a former reservation (`oldKept`); only a first hold has `room`.
 */
export interface JustHeld {
  id: string;
  oldKept?: boolean;
  room?: string;
  /** Somebody changed the reservation while proposing new dates. */
  changed?: boolean;
  /** New dates were held, but the reading after it failed. */
  unreadSince?: number;
}

export interface ArrivalHandoffValue {
  arrival: JustHeld | undefined;
  handOff: (next: JustHeld) => void;
  clear: () => void;
}

const noop = () => undefined;

export const ArrivalHandoff = createContext<ArrivalHandoffValue>({
  arrival: undefined,
  handOff: noop,
  clear: noop,
});

/** Owned by the reservations page so returning from step 2 via `history.back()` hands its outcome to step 1. */
export function useArrivalHandoffState(): ArrivalHandoffValue {
  const [arrival, setArrival] = useState<JustHeld>();
  const handOff = useCallback((next: JustHeld) => setArrival(next), []);
  const clear = useCallback(() => setArrival(undefined), []);

  return useMemo(() => ({ arrival, handOff, clear }), [arrival, handOff, clear]);
}

export const useArrivalHandoff = () => useContext(ArrivalHandoff);
